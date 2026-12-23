// Motor em tempo real: 1 linha captura e processa; cada saida tem a sua linha.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ViolaoLimpo
{
    static class Native
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateEventW(IntPtr a, bool manual, bool init, string n);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] public static extern int WaitForSingleObject(IntPtr h, int ms);
        [DllImport("avrt.dll", CharSet = CharSet.Unicode)] public static extern IntPtr AvSetMmThreadCharacteristicsW(string t, ref int idx);
        [DllImport("avrt.dll")] public static extern bool AvSetMmThreadPriority(IntPtr h, int p);
        [DllImport("avrt.dll")] public static extern bool AvRevertMmThreadCharacteristics(IntPtr h);
        public static IntPtr ProAudio() { int i = 0; var h = AvSetMmThreadCharacteristicsW("Pro Audio", ref i); if (h != IntPtr.Zero) AvSetMmThreadPriority(h, 1); Thread.CurrentThread.Priority = ThreadPriority.Highest; return h; }
    }

    public static class Setup
    {
        // Abre em modo compartilhado com o menor periodo >= pedido. "RAW" desliga as "melhorias" do Windows.
        static T Patient<T>(Func<T> f) { for (int i = 0; ; i++) try { return f(); } catch (AudioException e) { if (e.Code != unchecked((int)0x8889000A) || i == 5) throw; Thread.Sleep(40); } }
        public static IAudioClient3 Shared(string id, bool raw, int frames48, IntPtr ev, out WaveFormatExt w, out int period) { WaveFormatExt a = new WaveFormatExt(); int b = 0; var c = Patient(delegate { return Shared1(id, raw, frames48, ev, out a, out b); }); w = a; period = b; return c; }
        public static IAudioClient3 Exclusive(string id, int frames48, IntPtr ev, out WaveFormatExt w, out int period) { WaveFormatExt a = new WaveFormatExt(); int b = 0; var c = Patient(delegate { return Exclusive1(id, frames48, ev, out a, out b); }); w = a; period = b; return c; }
        static IAudioClient3 Shared1(string id, bool raw, int frames48, IntPtr ev, out WaveFormatExt w, out int period)
        {
            IAudioClient3 c = null; IntPtr f = IntPtr.Zero; int hr = 0; w = new WaveFormatExt(); period = 0;
            for (int tryRaw = raw ? 1 : 0; tryRaw >= 0; tryRaw--)
            {
                c = Devices.Open(id); var p = new AudioClientProperties { Size = 16, Options = tryRaw }; hr = c.SetClientProperties(ref p); if (hr < 0 && tryRaw == 1) continue;
                Devices.Check(c.GetMixFormat(out f), "ler o formato do aparelho"); w = WaveFormatExt.Read(f);
                uint d, u, mi, ma; hr = c.GetSharedModeEnginePeriod(f, out d, out u, out mi, out ma);
                if (hr >= 0)
                {
                    uint q = (uint)Math.Ceiling(frames48 * (double)w.Rate / 48000 / u) * u; q = Math.Max(mi, Math.Min(ma, q));
                    hr = c.InitializeSharedAudioStream(0x40000, q, f, IntPtr.Zero); period = (int)q;
                    if (hr == unchecked((int)0x88890028)) // outro programa ja fixou o periodo
                    { IntPtr f2; c.GetCurrentSharedModeEnginePeriod(out f2, out q); hr = c.InitializeSharedAudioStream(0x40000, q, f, IntPtr.Zero); period = (int)q; }
                }
                Marshal.FreeCoTaskMem(f); if (hr >= 0) break;
            }
            Devices.Check(hr, "iniciar o aparelho"); Devices.Check(c.SetEventHandle(ev), "iniciar o aparelho"); return c;
        }
        public static double SharedMs(string id) { try { var c = Devices.Open(id); IntPtr f; if (c.GetMixFormat(out f) < 0) return 0; var w = WaveFormatExt.Read(f); uint d, u, mi, ma; int hr = c.GetSharedModeEnginePeriod(f, out d, out u, out mi, out ma); Marshal.FreeCoTaskMem(f); return hr < 0 ? 10 : 1000.0 * mi / w.Rate; } catch (AudioException) { return 0; } }
        static IAudioClient3 Exclusive1(string id, int frames48, IntPtr ev, out WaveFormatExt w, out int period)
        {
            int[,] fm = { { 32, 24 }, { 24, 24 }, { 16, 16 } }; int last = unchecked((int)0x88890008);
            foreach (int chs in new[] { 2, 1 }) foreach (int rate in new[] { 48000, 44100, 96000, 192000 }) for (int k = 0; k < 3; k++)
                {
                    w = WaveFormatExt.Make(rate, chs, fm[k, 0], fm[k, 1], false); var c = Devices.Open(id);
                    int hr = c.IsFormatSupported(1, ref w, IntPtr.Zero); if (hr != 0) { if (hr != last && hr < 0) last = hr; continue; }
                    long def, min; c.GetDevicePeriod(out def, out min); long per = Math.Max(min, (long)(1e7 * frames48 / 48000));
                    hr = c.Initialize(1, 0x40000, per, per, ref w, IntPtr.Zero);
                    if (hr == unchecked((int)0x88890019)) { int n; c.GetBufferSize(out n); per = (long)(1e7 * n / rate + 0.5); c = Devices.Open(id); hr = c.Initialize(1, 0x40000, per, per, ref w, IntPtr.Zero); }
                    Devices.Check(hr, "abrir o aparelho no modo rápido"); Devices.Check(c.SetEventHandle(ev), "iniciar o aparelho"); c.GetBufferSize(out period); return c;
                }
            Devices.Check(last, "abrir o aparelho no modo rápido"); throw new InvalidOperationException();
        }
    }

    // Grava WAV estereo 24 bits a 48 kHz, numa linha separada para nao atrapalhar o som.
    public sealed class Recorder
    {
        const int Size = 1 << 18, Mask = Size - 1; readonly float[] b = new float[Size]; long wp, rp; volatile bool stop; readonly Thread th; readonly FileStream fs; public readonly string Path; long bytes; public Exception Error;
        public double Seconds { get { return Volatile.Read(ref wp) / 96000.0; } } public long Frames { get { return Volatile.Read(ref wp) / 2; } }
        public Recorder(string path) { Path = path; fs = new FileStream(path, FileMode.CreateNew); fs.Write(new byte[44], 0, 44); th = new Thread(Run) { IsBackground = false }; th.Start(); }
        public void Write(float[] l, float[] r, int n) { long w = wp; for (int i = 0; i < n; i++) { b[(w++) & Mask] = l[i]; b[(w++) & Mask] = r[i]; } Volatile.Write(ref wp, w); }
        public void WaitRoom() { while (Volatile.Read(ref wp) - Volatile.Read(ref rp) > Size / 2 && th.IsAlive) Thread.Sleep(1); }
        public void Finish() { stop = true; th.Join(5000); if (Error != null) throw Error; }
        void Run()
        {
            try
            {
                var o = new byte[3 * 8192]; long mark = 0;
                while (true)
                {
                    bool s = stop; long w = Volatile.Read(ref wp);
                    while (rp < w) { int n = 0; long q = rp; while (q < w && n < o.Length) { int v = (int)(Math.Max(-1f, Math.Min(1f, b[(q++) & Mask])) * 8388607); o[n++] = (byte)v; o[n++] = (byte)(v >> 8); o[n++] = (byte)(v >> 16); } Volatile.Write(ref rp, q); fs.Write(o, 0, n); bytes += n; }
                    if (bytes - mark > 288000 * 5) { mark = bytes; Header(); } // se o PC cair, a gravacao ate aqui continua abrindo
                    if (s) break; Thread.Sleep(50);
                }
                Header();
            }
            catch (Exception e) { Error = e; } finally { fs.Dispose(); }
        }
        void Header()
        {
            fs.Position = 0; var m = new BinaryWriter(fs); m.Write(0x46464952); m.Write((uint)(36 + bytes)); m.Write(0x45564157); m.Write(0x20746d66); m.Write(16); m.Write((short)1); m.Write((short)2);
            m.Write(48000); m.Write(288000); m.Write((short)6); m.Write((short)24); m.Write(0x61746164); m.Write((uint)bytes); m.Flush(); fs.Position = 44 + bytes;
        }
    }

    // Som circular a 48 kHz: um escreve, varios leem, cada um no relogio da sua placa.
    public abstract class Sound
    {
        public const int Size = 65536, Mask = Size - 1; public readonly float[] L = new float[Size], R = new float[Size]; long w;
        public volatile float BlockFrames = 128, AgeMs, Margin; public volatile bool Active, Hear, Send;
        public long Written { get { return Volatile.Read(ref w); } }
        public void Write(float[] l, float[] r, int n) { long p = w; for (int i = 0; i < n; i++) { L[(p + i) & Mask] = l[i]; R[(p + i) & Mask] = r[i]; } Volatile.Write(ref w, p + n); }
    }
    public sealed class PlainSound : Sound { }

    public sealed class Feed
    {
        public readonly Sound S; readonly Sinc sinc; readonly double step, rate, min; readonly int half; double pos, avg, integ, ratio = 1, extra, fade; bool run; double good;
        public volatile int Empty; public volatile float DelayMs, Ppm; // atraso desde a captura ate a leitura
        static readonly Dictionary<double, Sinc> tables = new Dictionary<double, Sinc>();
        public Feed(Sound s, int outRate, double minExtra) { S = s; rate = outRate; step = 48000.0 / outRate; lock (tables) if (!tables.TryGetValue(step, out sinc)) tables[step] = sinc = new Sinc(step); half = sinc.Taps / 2; min = extra = minExtra + s.Margin; }
        static double Clamp(double v, double m) { return v > m ? m : v < -m ? -m : v; }
        public void Mix(float[] l, float[] r, int n, bool on)
        {
            long wp = S.Written; double target = S.BlockFrames * 0.5 + extra, need = n * step * ratio + half;
            if (!run && S.Active && wp > need + target + half) { run = true; pos = wp - need - target; avg = target; fade = 0; }
            if (!run) return;
            double left = wp - (pos + need);
            if (left < 0) { run = false; fade = 0; if (S.Active) { Empty++; extra = Math.Min(min + 480, extra + 48); good = 0; } return; }
            if (left > target + 1200 + n) { pos = wp - need - target; avg = target; fade = 0; }
            avg += (left - avg) * Math.Min(1, n / (0.4 * rate)); double e = avg - target; integ = Clamp(integ + e * 1.5e-6 * n / rate, 0.001); ratio = 1 + Clamp(e * 1e-5 + integ, 0.0015); Ppm = (float)((ratio - 1) * 1e6);
            DelayMs = S.AgeMs + (float)((avg + half + S.BlockFrames * 0.5) / 48); good += n / rate; if (good > 60 && extra > min) { extra = Math.Max(min, extra - 12); good = 0; }
            double st = step * ratio; if (!on && fade < 1e-4) { fade = 0; pos += st * n; return; }
            double tf = on ? 1 : 0;
            for (int i = 0; i < n; i++) { long i0 = (long)pos; double fr = pos - i0; fade += (tf - fade) * 0.01; l[i] += sinc.At(S.L, Sound.Mask, i0, fr) * (float)fade; r[i] += sinc.At(S.R, Sound.Mask, i0, fr) * (float)fade; pos += st; }
        }
    }

    public sealed class Output
    {
        volatile Feed[] feeds = new Feed[0]; Thread th; volatile bool stop; readonly ManualResetEvent ready = new ManualResetEvent(false); readonly int want;
        public readonly string Id; public readonly bool Exclusive, Cable; public Exception Error; public volatile bool Failed; public volatile int Late, Period, Rate = 48000; public volatile float Gain = 1, BufferMs, Peak;
        public Output(string id, bool excl, bool cable, int frames) { Id = id; Exclusive = excl; Cable = cable; want = frames; }
        public Feed[] Feeds { get { return feeds; } }
        public Feed Find(Sound s) { foreach (var f in feeds) if (f.S == s) return f; return null; }
        public void Connect(IEnumerable<Sound> l) { var n = new List<Feed>(); foreach (var s in l) n.Add(Find(s) ?? new Feed(s, Rate, 96)); feeds = n.ToArray(); }
        public void Start() { th = new Thread(Run) { IsBackground = true, Name = "saida" }; th.SetApartmentState(ApartmentState.MTA); th.Start(); ready.WaitOne(5000); if (Error != null) throw Error; }
        public void Stop() { stop = true; if (th != null) th.Join(2000); }

        unsafe void Run()
        {
            IntPtr ev = Native.CreateEventW(IntPtr.Zero, false, false, null), mm = IntPtr.Zero; IAudioClient3 c = null; object svc = null;
            try
            {
                int per; WaveFormatExt w; c = Exclusive ? Setup.Exclusive(Id, want, ev, out w, out per) : Setup.Shared(Id, false, want, ev, out w, out per);
                Period = per; Rate = (int)w.Rate; object o; var iid = typeof(IAudioRenderClient).GUID; Devices.Check(c.GetService(ref iid, out o), "iniciar a saída"); svc = o; var rc = (IAudioRenderClient)o;
                long lat; c.GetStreamLatency(out lat); IntPtr d; if (rc.GetBuffer(per, out d) >= 0) rc.ReleaseBuffer(per, 2);
                float[] l = new float[16384], r = new float[16384]; double lim = 1, gain = Gain; long last = 0; uint rng = 1; int settled = 0;
                Devices.Check(c.Start(), "iniciar a saída"); ready.Set(); mm = Native.ProAudio();
                while (!stop)
                {
                    if (Native.WaitForSingleObject(ev, 500) != 0) { int q; Devices.Check(c.GetCurrentPadding(out q), "continuar tocando"); continue; }
                    long now = Stopwatch.GetTimestamp(); if (last != 0 && settled++ > 300 && (now - last) * 1.0 / Stopwatch.Frequency > (Exclusive ? 1.8 : 2.5) * per / w.Rate) Late++; last = now;
                    int n = per; if (!Exclusive) { int pad; Devices.Check(c.GetCurrentPadding(out pad), "continuar tocando"); n = (per * 1000L / w.Rate >= 6 ? per : 2 * per) - pad; if (n <= 0) continue; }
                    Devices.Check(rc.GetBuffer(n, out d), "continuar tocando"); BufferMs = (float)(1000 * (Exclusive ? 2.0 * per / w.Rate : (double)n / w.Rate + lat / 1e7));
                    Array.Clear(l, 0, n); Array.Clear(r, 0, n); var fs = feeds; for (int i = 0; i < fs.Length; i++) fs[i].Mix(l, r, n, Cable ? fs[i].S.Send : fs[i].S.Hear);
                    byte* q8 = (byte*)d; int ch = w.Channels, bs = w.Bits / 8; float pk = Peak;
                    for (int i = 0; i < n; i++)
                    {
                        gain += (Gain - gain) * 0.002; double a = l[i] * gain, b = r[i] * gain, m = Math.Max(Math.Abs(a), Math.Abs(b)) * lim; if (m > 0.95) lim *= 0.95 / m; else lim += (1 - lim) * 0.0002;
                        float L = (float)(a * lim), R = (float)(b * lim); if (L > pk) pk = L; if (ch == 1) L = 0.5f * (L + R);
                        for (int k = 0; k < ch; k++, q8 += bs)
                        {
                            float v = k == 0 ? L : k == 1 ? R : 0;
                            if (w.IsFloat) *(float*)q8 = v;
                            else if (bs == 2)
                            {
                                double z = v * 32767.0; if (Math.Abs(v) > 1e-6f) { rng = rng * 1664525 + 1013904223; double t = (rng >> 16) / 65536.0; rng = rng * 1664525 + 1013904223; z += t - (rng >> 16) / 65536.0; }
                                *(short*)q8 = (short)Math.Max(-32768, Math.Min(32767, Math.Round(z)));
                            }
                            else { int z = (int)(v * 8388607.0); if (bs == 4) *(int*)q8 = z << 8; else { q8[0] = (byte)z; q8[1] = (byte)(z >> 8); q8[2] = (byte)(z >> 16); } }
                        }
                    }
                    Peak = pk; Devices.Check(rc.ReleaseBuffer(n, 0), "continuar tocando");
                }
            }
            catch (Exception e) { Error = e; Failed = true; }
            finally { if (c != null) { c.Stop(); c.Reset(); if (svc != null) Marshal.FinalReleaseComObject(svc); Marshal.FinalReleaseComObject(c); } if (mm != IntPtr.Zero) Native.AvRevertMmThreadCharacteristics(mm); Native.CloseHandle(ev); ready.Set(); }
        }
    }

    // Uma entrada (violao, microfone...): captura, limpa e publica o som.
    public sealed class Source : Sound
    {
        public readonly Chain Chain = new Chain(); public volatile int Channel, UsingChannel = 1, Glitch, Period, Rate = 48000; public volatile bool Failed, Fast, WantFast; public volatile float Load; public Exception Error;
        Thread th; volatile bool stop; ManualResetEvent ready; static bool warm;
        public bool Running { get { return th != null && !Failed; } }
        public void Start(string id, bool fast, int frames)
        {
            Stop(); stop = false; Failed = false; Error = null; ready = new ManualResetEvent(false); WantFast = fast;
            th = new Thread(delegate() { Run(id, fast, frames); }) { IsBackground = true, Name = "captura" }; th.SetApartmentState(ApartmentState.MTA); th.Start(); ready.WaitOne(5000); if (Error != null) { th = null; throw Error; }
        }
        public void Stop() { Active = false; stop = true; if (th != null) th.Join(2000); th = null; }

        unsafe void Run(string id, bool fast, int frames)
        {
            IntPtr ev = Native.CreateEventW(IntPtr.Zero, false, false, null), mm = IntPtr.Zero; IAudioClient3 c = null; object svc = null;
            try
            {
                WaveFormatExt w = new WaveFormatExt(); int per = 0; Fast = false;
                if (fast) try { c = Setup.Exclusive(id, frames, ev, out w, out per); Fast = true; } catch (AudioException) { c = null; } // ocupado por outro programa: divide com ele
                if (c == null) c = Setup.Shared(id, true, frames, ev, out w, out per);
                bool excl = Fast; Period = per; Rate = (int)w.Rate; object o; var iid = typeof(IAudioCaptureClient).GUID; Devices.Check(c.GetService(ref iid, out o), "iniciar a entrada"); svc = o; var cc = (IAudioCaptureClient)o;
                double step = w.Rate / 48000.0; bool same = w.Rate == 48000; var sinc = new Sinc(step); int half = sinc.Taps / 2, ch = w.Channels; BlockFrames = (float)(per / step);
                const int M = 65535; float[] ring = new float[M + 1], x = new float[8192], l = new float[8192], r = new float[8192]; long wp = 0; double pos = 0; bool right = false; var side = new SidePicker(w.Rate);
                if (!warm) { warm = true; var dummy = new Chain(); for (int i = 0; i < 40; i++) { Array.Clear(x, 0, x.Length); dummy.Process(x, 512, l, r); } }
                Devices.Check(c.Start(), "iniciar a entrada"); Active = true; ready.Set(); mm = Native.ProAudio(); double tick = 1e7 / Stopwatch.Frequency; bool first = true;
                while (!stop)
                {
                    if (Native.WaitForSingleObject(ev, 500) != 0) { int q; Devices.Check(c.GetCurrentPadding(out q), "continuar ouvindo a entrada"); continue; }
                    int n = 1; if (!excl) Devices.Check(cc.GetNextPacketSize(out n), "continuar ouvindo a entrada");
                    while (n > 0)
                    {
                        IntPtr d; int fl; long dev, qpc; int hr = cc.GetBuffer(out d, out n, out fl, out dev, out qpc); Devices.Check(hr, "continuar ouvindo a entrada"); if (hr != 0 || n == 0) break;
                        long t0 = Stopwatch.GetTimestamp(); if ((fl & 1) != 0 && !first) Glitch++; first = false;
                        float age = (float)((t0 * tick - qpc) / 1e4 - n * 1000.0 / w.Rate); if (age >= 0 && age < 100) AgeMs += (age - AgeMs) * 0.02f;
                        byte* p = (byte*)d; int bs = w.Bits / 8, mode = Channel; bool sil = (fl & 2) != 0;
                        for (int i = 0; i < n; i++, p += w.BlockAlign)
                        {
                            float a = sil ? 0 : Get(p, bs, w.IsFloat), b = ch > 1 ? (sil ? 0 : Get(p + bs, bs, w.IsFloat)) : a; side.Add(a, b);
                            ring[(wp + i) & M] = ch == 1 || mode == 1 ? a : mode == 2 ? b : mode == 3 ? 0.5f * (a + b) : right ? b : a;
                        }
                        wp += n; cc.ReleaseBuffer(n); right = side.Decide(); UsingChannel = ch == 1 ? 0 : mode == 0 ? (right ? 2 : 1) : mode; int m = 0;
                        if (same) { while (pos < wp && m < x.Length) x[m++] = ring[(long)pos++ & M]; }
                        else while (pos + half + 1 < wp && m < x.Length) { long i0 = (long)pos; x[m++] = sinc.At(ring, M, i0, pos - i0); pos += step; }
                        Chain.Process(x, m, l, r); Write(l, r, m); Load += (float)((Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency / (n / (double)w.Rate) - Load) * 0.01f;
                        if (excl) break; Devices.Check(cc.GetNextPacketSize(out n), "continuar ouvindo a entrada");
                    }
                }
            }
            catch (Exception e) { Error = e; Failed = true; }
            finally { Active = false; if (c != null) { c.Stop(); if (svc != null) Marshal.FinalReleaseComObject(svc); Marshal.FinalReleaseComObject(c); } if (mm != IntPtr.Zero) Native.AvRevertMmThreadCharacteristics(mm); Native.CloseHandle(ev); ready.Set(); }
        }
        static unsafe float Get(byte* p, int bs, bool f) { return f ? *(float*)p : bs == 2 ? *(short*)p / 32768f : bs == 4 ? *(int*)p / 2147483648f : ((p[0] << 8 | p[1] << 16 | p[2] << 24) >> 8) / 8388608f; }
    }
}
