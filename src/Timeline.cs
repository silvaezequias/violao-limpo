// Gravacao em faixas e reproducao. Uma linha de tempo unica (relogio do PC) alinha todas as entradas.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace ViolaoLimpo
{
    // WAV estereo 24 bits / 48 kHz lido direto do disco.
    public sealed unsafe class WavMap : IDisposable
    {
        readonly MemoryMappedFile f; readonly MemoryMappedViewAccessor v; readonly byte* p; public readonly long Frames; public readonly string Path; public volatile float[] Peaks; const int Bin = 256; public const int PeakBin = Bin;
        public WavMap(string path)
        {
            Path = path; var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); long len = fs.Length; if (len <= 44) { fs.Dispose(); throw new InvalidDataException("Arquivo vazio: " + System.IO.Path.GetFileName(path)); }
            f = MemoryMappedFile.CreateFromFile(fs, null, 0, MemoryMappedFileAccess.Read, null, HandleInheritability.None, false); v = f.CreateViewAccessor(0, len, MemoryMappedFileAccess.Read); byte* b = null; v.SafeMemoryMappedViewHandle.AcquirePointer(ref b); p = b + 44; Frames = (len - 44) / 6;
        }
        public float At(long i, int ch) { byte* q = p + i * 6 + ch * 3; return (q[0] << 8 | q[1] << 16 | q[2] << 24) / 2147483648f; }
        public void BuildPeaks() { var r = new float[(int)(Frames / Bin) + 1]; for (long i = 0; i < Frames; i += 2) { float a = Math.Max(Math.Abs(At(i, 0)), Math.Abs(At(i, 1))); int k = (int)(i / Bin); if (a > r[k]) r[k] = a; } Peaks = r; }
        public void Dispose() { v.SafeMemoryMappedViewHandle.ReleasePointer(); v.Dispose(); f.Dispose(); }
    }
    public sealed class Track { public string Key, Name, Icon, Color; public volatile float Gain = 1; public volatile bool Mute, Solo; }
    public sealed class Clip // imutavel: editar = trocar por outro
    {
        public readonly Track T; public readonly WavMap W; public readonly long Start, Offset, Length; public long End { get { return Start + Length; } }
        public Clip(Track t, WavMap w, long start, long offset, long length) { T = t; W = w; if (start < 0) { offset -= start; length += start; start = 0; } Start = start; Offset = offset; Length = Math.Max(0, Math.Min(length, w.Frames - offset)); }
    }
    public sealed class Take { public Track T; public Source S; public Feed F; public Recorder R; public long Start; public float[] Peaks = new float[4096]; public volatile int Count; internal float cur; internal int fill; public float ShiftMs; }

    public sealed class Timeline
    {
        public readonly PlainSound Player = new PlainSound { Active = true, Hear = true, BlockFrames = 240, Margin = 240 };
        volatile Clip[] clips = new Clip[0]; volatile Take[] takes = new Take[0]; long pos; volatile bool playing, stop; readonly object gate = new object(); Thread th; volatile Feed[] idle = new Feed[0]; public volatile int Stalls;
        public readonly List<Track> Tracks = new List<Track>(); readonly Dictionary<string, WavMap> maps = new Dictionary<string, WavMap>(StringComparer.OrdinalIgnoreCase); readonly Stack<Clip[]> undo = new Stack<Clip[]>();
        public string Folder; public volatile int Version;
        [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms); [DllImport("winmm.dll")] static extern int timeEndPeriod(int ms);
        [StructLayout(LayoutKind.Sequential)] struct Throttle { public int Version, Control, State; }
        [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr p, int cls, ref Throttle t, int size); [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        // o Windows 11 deixa o relogio lento em janelas minimizadas; aqui isso causaria falhas no som
        public static void KeepTimer() { var t = new Throttle { Version = 1, Control = 5, State = 0 }; SetProcessInformation(GetCurrentProcess(), 4, ref t, 12); }

        public Clip[] Clips { get { return clips; } } public Take[] Takes { get { return takes; } }
        public bool Playing { get { return playing; } } public bool Recording { get { return takes.Length > 0; } }
        public long Pos { get { return Volatile.Read(ref pos); } set { lock (gate) if (takes.Length == 0) pos = Math.Max(0, value); } }
        public long End { get { long e = 0; foreach (var c in clips) e = Math.Max(e, c.End); return e; } }
        public bool CanUndo { get { return undo.Count > 0; } }

        public void Start() { th = new Thread(Run) { IsBackground = true, Name = "timeline" }; th.Start(); }
        public void Close() { if (Recording) StopAll(0); stop = true; if (th != null) th.Join(1000); }
        public void Listen(IEnumerable<Source> l) { idle = l.Select(s => idle.FirstOrDefault(f => f.S == s) ?? new Feed(s, 48000, 1440)).ToArray(); }

        void Run()
        {
            const int B = 240; float[] l = new float[B], r = new float[B], a = new float[B], b = new float[B]; long t0 = Stopwatch.GetTimestamp(), done = 0; KeepTimer(); timeBeginPeriod(1); var mm = Native.ProAudio();
            while (!stop)
            {
                long due = (long)((Stopwatch.GetTimestamp() - t0) * 48000.0 / Stopwatch.Frequency); if (due - done > 24000) { done = due - B; Stalls++; }
                while (done + B <= due)
                {
                    done += B; Array.Clear(l, 0, B); Array.Clear(r, 0, B);
                    lock (gate)
                    {
                        var tk = takes; if (playing) { Render(clips, pos, l, r, B, false); }
                        foreach (var f in idle)
                        {
                            Take t = null; foreach (var z in tk) if (z.F == f) t = z; Array.Clear(a, 0, B); Array.Clear(b, 0, B); f.Mix(a, b, B, true); if (t == null) continue;
                            t.R.Write(a, b, B); for (int i = 0; i < B; i++) { float m = Math.Max(Math.Abs(a[i]), Math.Abs(b[i])); if (m > t.cur) t.cur = m; if (++t.fill == WavMap.PeakBin) { if (t.Count == t.Peaks.Length) { var n = new float[t.Count * 2]; Array.Copy(t.Peaks, n, t.Count); t.Peaks = n; } t.Peaks[t.Count] = t.cur; t.Count++; t.cur = 0; t.fill = 0; } }
                        }
                        if (playing) { pos += B; if (tk.Length == 0 && pos >= End) playing = false; }
                    }
                    Player.Write(l, r, B);
                }
                Thread.Sleep(3);
            }
            timeEndPeriod(1); if (mm != IntPtr.Zero) Native.AvRevertMmThreadCharacteristics(mm);
        }
        static void Render(Clip[] cs, long at, float[] l, float[] r, int n, bool recorded)
        {
            bool solo = false; foreach (var c in cs) solo |= c.T.Solo;
            foreach (var c in cs)
            {
                if (c.T.Mute || (solo && !c.T.Solo) || c.Start >= at + n || c.End <= at) continue; float g = c.T.Gain; int i0 = (int)Math.Max(0, c.Start - at), i1 = (int)Math.Min(n, c.End - at);
                for (int i = i0; i < i1; i++) { long k = at + i - c.Start; float e = Math.Min(1, Math.Min(k, c.Length - 1 - k) / 240f) * g; l[i] += c.W.At(c.Offset + k, 0) * e; r[i] += c.W.At(c.Offset + k, 1) * e; } // 5 ms de entrada/saida evitam estalo nos cortes
            }
        }
        public void Play() { lock (gate) { if (takes.Length > 0) return; if (pos >= End) pos = 0; playing = clips.Length > 0; } }
        public void Record(IList<KeyValuePair<Source, Track>> what)
        {
            if (Recording || what.Count == 0) return; if (Folder == null) throw new InvalidOperationException("sem pasta"); Directory.CreateDirectory(Folder); var l = new List<Take>();
            try { foreach (var x in what) l.Add(new Take { S = x.Key, T = x.Value, F = idle.First(f => f.S == x.Key), R = new Recorder(NewFile(x.Value.Name)) }); }
            catch { foreach (var t in l) t.R.Finish(); throw; }
            lock (gate) { foreach (var t in l) t.Start = pos; takes = l.ToArray(); playing = true; }
        }
        public string NewFile(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_'); for (int i = 1; ; i++) { string p = Path.Combine(Folder, name + " " + i + ".wav"); if (!File.Exists(p)) return p; }
        }
        // heardMs = atraso ate o fone do que estava tocando; recua a gravacao para cair exatamente no tempo que o musico ouviu
        public string StopAll(float heardMs)
        {
            Take[] t; bool had; lock (gate) { t = takes; takes = new Take[0]; playing = false; had = clips.Length > 0; } if (t.Length == 0) return null;
            var n = new List<Clip>(clips); string err = null;
            foreach (var x in t)
            {
                try { x.R.Finish(); } catch (Exception e) { err = e.Message; }
                x.ShiftMs = x.F.DelayMs + (had ? heardMs : 0); try { var m = Map(x.R.Path); if (m.Frames > 960) n.Add(new Clip(x.T, m, x.Start - (long)(x.ShiftMs * 48), 0, m.Frames)); } catch (Exception e) { err = e.Message; }
            }
            Edit(n.ToArray()); return err;
        }
        public WavMap Map(string path) { WavMap m; if (maps.TryGetValue(path, out m)) return m; m = new WavMap(path); maps[path] = m; ThreadPool.QueueUserWorkItem(delegate { m.BuildPeaks(); Version++; }); return m; }
        public void Edit(Clip[] n) { undo.Push(clips); clips = n; Version++; Save(); }
        public void Undo() { if (undo.Count == 0 || Recording) return; clips = undo.Pop(); foreach (var c in clips) if (!Tracks.Contains(c.T)) Tracks.Add(c.T); Version++; Save(); }
        public void Replace(Clip a, params Clip[] b) { Edit(clips.Where(c => c != a).Concat(b).ToArray()); }

        public void Clear() { lock (gate) { playing = false; clips = new Clip[0]; pos = 0; } undo.Clear(); Folder = null; Thread.Sleep(30); foreach (var m in maps.Values) { while (m.Peaks == null) Thread.Sleep(5); m.Dispose(); } maps.Clear(); Tracks.Clear(); Version++; }
        static string N(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }
        static string S(string s) { return (s ?? "").Replace('|', '/'); }
        public void Save()
        {
            if (Folder == null || !Directory.Exists(Folder)) return; var o = new List<string>();
            foreach (var t in Tracks) o.Add(string.Join("|", "faixa", S(t.Key), S(t.Name), S(t.Icon), S(t.Color), N(t.Gain), t.Mute ? "1" : "0", t.Solo ? "1" : "0"));
            foreach (var c in clips) o.Add(string.Join("|", "trecho", S(c.T.Key), Path.GetFileName(c.W.Path), c.Start.ToString(), c.Offset.ToString(), c.Length.ToString()));
            string p = Path.Combine(Folder, "projeto.txt"); File.WriteAllLines(p + ".tmp", o.ToArray()); if (File.Exists(p)) File.Replace(p + ".tmp", p, null); else File.Move(p + ".tmp", p);
        }
        public int Load(string folder) // devolve quantos arquivos faltaram
        {
            Clear(); Folder = folder; int lost = 0; var l = new List<Clip>(); string p = Path.Combine(folder, "projeto.txt"); if (!File.Exists(p)) return 0;
            foreach (var line in File.ReadAllLines(p))
            {
                var a = line.Split('|');
                try
                {
                    if (a[0] == "faixa") Tracks.Add(new Track { Key = a[1], Name = a[2], Icon = a[3], Color = a[4], Gain = float.Parse(a[5], CultureInfo.InvariantCulture), Mute = a[6] == "1", Solo = a[7] == "1" });
                    else if (a[0] == "trecho") l.Add(new Clip(Tracks.First(t => t.Key == a[1]), Map(Path.Combine(folder, Path.GetFileName(a[2]))), long.Parse(a[3]), long.Parse(a[4]), long.Parse(a[5])));
                }
                catch (Exception) { lost++; }
            }
            clips = l.ToArray(); Version++; return lost;
        }
        public void Export(string path)
        {
            var cs = clips; long end = End; var r = new Recorder(path); float[] a = new float[4800], b = new float[4800]; double lim = 1;
            try { for (long p = 0; p < end; p += 4800) { Array.Clear(a, 0, 4800); Array.Clear(b, 0, 4800); Render(cs, p, a, b, 4800, true); for (int i = 0; i < 4800; i++) { double m = Math.Max(Math.Abs(a[i]), Math.Abs(b[i])) * lim; if (m > 0.97) lim *= 0.97 / m; else lim += (1 - lim) * 0.0002; a[i] *= (float)lim; b[i] *= (float)lim; } r.WaitRoom(); r.Write(a, b, 4800); } }
            finally { r.Finish(); }
        }
        // Importa WAV de qualquer taxa (16/24/32 bits ou float) para a gravacao atual.
        public string Import(string path)
        {
            byte[] d = File.ReadAllBytes(path); if (d.Length < 44 || BitConverter.ToUInt32(d, 0) != 0x46464952) throw new InvalidDataException("Só consigo importar arquivos WAV."); int p = 12, ch = 0, rate = 0, bits = 0, tag = 0, at = 0, len = 0;
            while (p + 8 <= d.Length) { uint id = BitConverter.ToUInt32(d, p); long n = BitConverter.ToUInt32(d, p + 4); if (id == 0x20746d66) { tag = BitConverter.ToUInt16(d, p + 8); ch = BitConverter.ToUInt16(d, p + 10); rate = BitConverter.ToInt32(d, p + 12); bits = BitConverter.ToUInt16(d, p + 22); if (tag == 0xFFFE) tag = BitConverter.ToUInt16(d, p + 32); } else if (id == 0x61746164) { at = p + 8; len = (int)Math.Min(n, d.Length - at); break; } p += (int)Math.Min(int.MaxValue / 2, 8 + n + (n & 1)); if (p < 0) break; }
            if (at == 0 || ch == 0 || rate <= 0 || !((tag == 1 && (bits == 16 || bits == 24 || bits == 32)) || (tag == 3 && bits == 32))) throw new InvalidDataException("Este formato de WAV não é aceito."); int bs = bits / 8, fr = len / (bs * ch);
            int size = 1; while (size < fr + 512) size <<= 1; float[] l = new float[size], r = ch > 1 ? new float[size] : l; for (int i = 0; i < fr; i++) for (int c = 0; c < Math.Min(2, ch); c++) { int q = at + (i * ch + c) * bs; (c == 0 ? l : r)[i] = tag == 3 ? BitConverter.ToSingle(d, q) : bs == 2 ? BitConverter.ToInt16(d, q) / 32768f : bs == 4 ? BitConverter.ToInt32(d, q) / 2147483648f : (d[q] << 8 | d[q + 1] << 16 | d[q + 2] << 24) / 2147483648f; }
            Directory.CreateDirectory(Folder); string o = NewFile(Path.GetFileNameWithoutExtension(path)); var w = new Recorder(o); float[] a = new float[4800], b = new float[4800]; double st = rate / 48000.0; long total = (long)(fr / st); var s = new Sinc(st);
            try { for (long k = 0; k < total; ) { int n = (int)Math.Min(4800, total - k); for (int i = 0; i < n; i++, k++) { double x = k * st; long i0 = (long)x; if (rate == 48000) { a[i] = l[i0]; b[i] = r[i0]; } else { a[i] = s.At(l, size - 1, i0, x - i0); b[i] = s.At(r, size - 1, i0, x - i0); } } w.WaitRoom(); w.Write(a, b, n); } } finally { w.Finish(); }
            return o;
        }
    }
}
