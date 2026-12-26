// Processamento de som. Tudo roda a 48 kHz e nao aloca memoria depois de criado.
using System;

namespace ViolaoLimpo
{
    public sealed class Fft
    {
        readonly int n; readonly double[] cs, sn; readonly int[] rev;
        public Fft(int size)
        {
            n = size; cs = new double[n / 2]; sn = new double[n / 2]; rev = new int[n];
            for (int i = 0; i < n / 2; i++) { cs[i] = Math.Cos(2 * Math.PI * i / n); sn[i] = -Math.Sin(2 * Math.PI * i / n); }
            int bits = 0; while ((1 << bits) < n) bits++;
            for (int i = 0; i < n; i++) { int r = 0; for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b); rev[i] = r; }
        }
        public void Forward(double[] re, double[] im) { Run(re, im); }
        public void Inverse(double[] re, double[] im) { Run(im, re); double k = 1.0 / n; for (int i = 0; i < n; i++) { re[i] *= k; im[i] *= k; } }
        void Run(double[] re, double[] im)
        {
            for (int i = 0; i < n; i++) { int j = rev[i]; if (j > i) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
            for (int len = 2; len <= n; len <<= 1)
            {
                int h = len >> 1, st = n / len;
                for (int i = 0; i < n; i += len)
                    for (int j = 0, k = 0; j < h; j++, k += st)
                    {
                        int a = i + j, b = a + h; double xr = re[b] * cs[k] - im[b] * sn[k], xi = re[b] * sn[k] + im[b] * cs[k];
                        re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                    }
            }
        }
    }

    public sealed class Biquad
    {
        double b0 = 1, b1, b2, a1, a2, z1, z2;
        void Set(double B0, double B1, double B2, double A0, double A1, double A2) { b0 = B0 / A0; b1 = B1 / A0; b2 = B2 / A0; a1 = A1 / A0; a2 = A2 / A0; }
        public void HighPass(double f, double q) { double w = W(f), c = Math.Cos(w), al = Math.Sin(w) / (2 * q); Set((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al); }
        public void LowPass(double f, double q) { double w = W(f), c = Math.Cos(w), al = Math.Sin(w) / (2 * q); Set((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al); }
        public void Notch(double f, double q) { double w = W(f), c = Math.Cos(w), al = Math.Sin(w) / (2 * q); Set(1, -2 * c, 1, 1 + al, -2 * c, 1 - al); }
        public void Peak(double f, double q, double db) { double A = Math.Pow(10, db / 40), w = W(f), c = Math.Cos(w), al = Math.Sin(w) / (2 * q); Set(1 + al * A, -2 * c, 1 - al * A, 1 + al / A, -2 * c, 1 - al / A); }
        public void Shelf(double f, double db, bool high)
        {
            double A = Math.Pow(10, db / 40), w = W(f), c = Math.Cos(w), s = Math.Sin(w) / 2 * Math.Sqrt(2), r = 2 * Math.Sqrt(A) * s, k = high ? -1 : 1;
            Set(A * ((A + 1) - k * (A - 1) * c + r), k * 2 * A * ((A - 1) - k * (A + 1) * c), A * ((A + 1) - k * (A - 1) * c - r),
                (A + 1) + k * (A - 1) * c + r, -k * 2 * ((A - 1) + k * (A + 1) * c), (A + 1) + k * (A - 1) * c - r);
        }
        static double W(double f) { return 2 * Math.PI * f / 48000; }
        public double Run(double x) { double y = b0 * x + z1; z1 = b1 * x - a1 * y + z2; z2 = b2 * x - a2 * y; return y; }
    }

    // Vazamento: quanto do som de outra entrada (ex.: violao) aparece nesta (ex.: microfone), por frequencia.
    public sealed class Bleed
    {
        public readonly Chain From; public volatile bool Ready; public volatile int State; public volatile float Progress; // 1 aprendendo, 2 pronto, 3 nao ouviu a outra entrada
        internal readonly double[] C = new double[Denoiser.K], R = new double[Denoiser.K], num = new double[Denoiser.K], den = new double[Denoiser.K]; internal int frames, waited; internal bool restart;
        public Bleed(Chain from) { From = from; }
        public void Learn() { restart = true; Progress = 0; State = 1; }
        public double[] Get() { return (double[])C.Clone(); }
        public void Set(double[] c) { if (c == null || c.Length != C.Length) return; Array.Copy(c, C, C.Length); Ready = true; }
    }

    // Tira o chiado: compara o espectro com o do chiado aprendido e monta um filtro de fase minima.
    // O filtro age na amostra atual, entao nao existe o atraso de janela de um redutor FFT comum.
    public sealed class Denoiser
    {
        public const int N = 1024, H = 64, L = 512, K = N / 2 + 1, Bands = 20;
        readonly Fft fft = new Fft(N);
        readonly double[] win = new double[N], re = new double[N], im = new double[N], pw = new double[K], ps = new double[K];
        readonly double[] prevClean = new double[K], g = new double[K], noise = new double[K], raw = new double[K], wide = new double[K], acc = new double[K];
        readonly int[] lo = new int[Bands], hi = new int[Bands]; readonly double[] thr = new double[Bands], bandMax = new double[Bands];
        readonly float[] line = new float[2 * N]; int pos;
        float[] fir = new float[L], old = new float[L]; int hop;
        double gate = 1, gateTarget = 1, peak; int hold; float hopPeak, hpz, envF; int flatHold; double flat; float trip = float.MaxValue;

        public volatile bool HasProfile, Enabled = true;
        public volatile float Strength = 70, Silence = 50;   // 0..100
        public volatile int LearnState;                      // 0 parado, 1 aprendendo, 2 pronto, 3 ouviu som
        public volatile float LearnProgress; public volatile bool GateOpen = true;
        public volatile Bleed[] Bleeds = new Bleed[0]; readonly double[] bl = new double[K], re2 = new double[N], im2 = new double[N]; bool bleeding; int turn;
        int learnFrame; double lpk; const int Skip = 120, Learn = 1500, Sub = 75; readonly double[] sub = new double[Learn / Sub + 1];
        readonly double[][] learnBands; readonly double[] sort = new double[192];

        public Denoiser()
        {
            double e = 0;
            for (int i = 0; i < N; i++)
            {
                int fall = 64, rise = N - fall;
                win[i] = i < rise ? 0.5 - 0.5 * Math.Cos(Math.PI * i / rise) : 0.5 + 0.5 * Math.Cos(Math.PI * (i - rise + 1) / (fall + 1)); e += win[i] * win[i];
            }
            e = 1 / Math.Sqrt(e); for (int i = 0; i < N; i++) win[i] *= e;
            double f = 2; for (int b = 0; b < Bands; b++) { lo[b] = Math.Min((int)f, 400); f = Math.Max(f + 3, f * 1.29); hi[b] = Math.Max(lo[b], Math.Min(K - 2, (int)f - 1)); }
            learnBands = new double[Learn][]; for (int i = 0; i < Learn; i++) learnBands[i] = new double[Bands];
            for (int i = 0; i < K; i++) g[i] = 1; fir[0] = old[0] = 1;
        }

        public void StartLearn() { learnFrame = 0; LearnProgress = 0; LearnState = 1; }
        public double[] GetProfile() { var r = new double[K + Bands + 1]; r[K + Bands] = peak; Array.Copy(noise, r, K); Array.Copy(thr, 0, r, K, Bands); return r; }
        public void SetProfile(double[] p) { if (p == null || p.Length != K + Bands + 1) return; Array.Copy(p, noise, K); Array.Copy(p, K, thr, 0, Bands); peak = p[K + Bands]; HasProfile = true; }
        public void ClearProfile() { HasProfile = false; }

        public unsafe void Process(float[] x, int n)
        {
            fixed (float* ln = line)
                for (int i = 0; i < n; i++)
                {
                    float v = x[i]; hpz += (v - hpz) * 0.06f; float av = Math.Abs(v - hpz); envF += (av - envF) * 0.0015f; if (av > hopPeak) hopPeak = av;
                    if (gateTarget == 0 && av > trip) { gateTarget = 1; hold = 20; } // ataque da nota: abre na hora, sem esperar a analise
                    if (av > 5 * envF && av > trip * 1.2f) { flatHold = 240; }        // idem com outras cordas ja soando
                    if (flatHold > 0) { flatHold--; flat += (1 - flat) * 0.15; } else flat *= 0.993;
                    pos = (pos - 1) & (N - 1); ln[pos] = ln[pos + N] = v;
                    double t = (hop + 1) / (double)H, y;
                    fixed (float* a = fir, b = old) y = Conv(a, ln + pos) * t + Conv(b, ln + pos) * (1 - t);
                    gate += (gateTarget - gate) * (gateTarget > gate ? 0.05 : 0.00014); // abre em ~1 ms, fecha em ~150 ms
                    if (gateTarget == 0 && gate < 1e-4) gate = 0;
                    if (flat > 1e-4) y += (v - y) * flat;
                    x[i] = (float)(y * gate);
                    if (++hop == H) { hop = 0; Analyze(); hopPeak = 0; }
                }
        }
        static unsafe double Conv(float* h, float* x)
        {
            float a = 0, b = 0, c = 0, d = 0;
            for (int i = 0; i < L; i += 8)
            {
                a += h[i] * x[i] + h[i + 4] * x[i + 4]; b += h[i + 1] * x[i + 1] + h[i + 5] * x[i + 5];
                c += h[i + 2] * x[i + 2] + h[i + 6] * x[i + 6]; d += h[i + 3] * x[i + 3] + h[i + 7] * x[i + 7];
            }
            return a + b + c + d;
        }

        void Analyze()
        {
            for (int i = 0; i < N; i++) { re[i] = line[pos + N - 1 - i] * win[i]; im[i] = 0; }
            fft.Forward(re, im);
            for (int k = 0; k < K; k++) pw[k] = re[k] * re[k] + im[k] * im[k] + 1e-20;
            if (LearnState == 1) LearnStep();
            var bs = Bleeds; bool anyBleed = false; bleeding = false; if (bs.Length > 0) anyBleed = Track(bs);
            bool prof = HasProfile, on = Enabled && (prof || anyBleed);
            if (!on) { for (int k = 0; k < K; k++) g[k] = 1; gateTarget = 1; GateOpen = true; }
            else
            {
                double s = Strength / 100.0, floor = Math.Pow(10, -(s * 48) / 20), over = 1 + 2 * s;
                for (int k = 0; k < K; k++) { int a = k > 0 ? k - 1 : 1, b = k < K - 1 ? k + 1 : K - 2; ps[k] = 0.25 * pw[a] + 0.5 * pw[k] + 0.25 * pw[b]; }
                for (int k = 0; k < K; k++)
                {
                    double pn = (prof ? noise[k] * over : 1e-13) + (anyBleed ? bl[k] * (2 + 5 * s) : 0), post = ps[k] / pn, xi = 0.97 * prevClean[k] / pn + 0.03 * Math.Max(post - 1, 0);
                    double w = xi / (1 + xi); prevClean[k] = w * w * ps[k]; raw[k] = s <= 0 ? 1 : Math.Max(floor, w);
                }
                // alarga e suaviza os vales: o chiado entre harmonicos vizinhos e mascarado, e o filtro nao mexe na fase das notas
                for (int k = 0; k < K; k++) { double m = 0; int r = 3 + k / 40; for (int j = Math.Max(0, k - r); j <= Math.Min(K - 1, k + r); j++) if (raw[j] > m) m = raw[j]; wide[k] = Math.Log(m); }
                for (int k = 0; k < K; k++) { double m = 0; int c = 0; for (int j = Math.Max(0, k - 3); j <= Math.Min(K - 1, k + 3); j++) { m += wide[j]; c++; } g[k] = Math.Max(Math.Exp(m / c), g[k] * 0.965); }
                double cut = Silence / 50.0; bool open = Silence <= 0;
                if (!open)
                {
                    double m = Math.Pow(4, cut - 1) * (gateTarget > 0 ? 0.7 : 1);
                    for (int b = 1; b < Bands && !open; b++) open = Opens(b, m, prof, anyBleed);
                }
                if (open) { hold = 150; gateTarget = 1; } else if (hold > 0) hold--; else gateTarget = 0;
                GateOpen = gateTarget > 0; trip = bleeding || !prof ? float.MaxValue : (float)(peak * 1.7 * Math.Pow(2, cut - 1));
                // com o corte fechado o filtro fica aberto, para o ataque seguinte sair inteiro
                if (!GateOpen && !bleeding) for (int k = 0; k < K; k++) { g[k] = 1; prevClean[k] = 0; }
            }
            Design();
        }
        bool Opens(int b, double m, bool prof, bool anyBleed)
        {
            double p = 0, q = 1e-13, v = 0; for (int k = lo[b]; k <= hi[b]; k++) { p += pw[k]; if (prof) q += noise[k]; if (anyBleed) v += bl[k]; }
            return p > (prof ? thr[b] : 30) * m * q + 6 * m * v;
        }
        // Estima o vazamento atual a partir do que a outra entrada esta captando agora (com cauda da sala).
        bool Track(Bleed[] bs)
        {
            bool any = false; turn ^= 1; Array.Clear(bl, 0, K);
            foreach (var b in bs)
            {
                if (turn == 0 || bs.Length > 2)
                {
                    b.From.CopyClean(re2, N); for (int i = 0; i < N; i++) { re2[i] *= win[i]; im2[i] = 0; } fft.Forward(re2, im2);
                    double e = 0; for (int k = 0; k < K; k++) { double p = re2[k] * re2[k] + im2[k] * im2[k]; if (k > 1) e += p; b.R[k] = Math.Max(p, b.R[k] * 0.945); }
                    if (b.State == 1) LearnBleed(b, e / K);
                }
                if (!b.Ready) continue; any = true; for (int k = 0; k < K; k++) bl[k] += b.C[k] * b.R[k];
            }
            if (any) { double v = 0, q = 1e-13; for (int k = 6; k < 220; k++) { v += bl[k]; if (HasProfile) q += noise[k]; } bleeding = v > 0.5 * q; }
            return any;
        }
        void LearnBleed(Bleed b, double level)
        {
            if (b.restart) { b.restart = false; b.frames = b.waited = 0; Array.Clear(b.num, 0, K); Array.Clear(b.den, 0, K); }
            if (level < 1e-7) { if (++b.waited > 375 * 15) b.State = 3; return; } // a outra entrada esta calada (-70 dB)
            for (int k = 0; k < K; k++) { b.num[k] += Math.Max(0, pw[k] - (HasProfile ? noise[k] : 0)); b.den[k] += b.R[k]; }
            const int need = 375 * 5; b.Progress = ++b.frames / (float)need; if (b.frames < need) return;
            for (int k = 0; k < K; k++) { double n = 0, d = 1e-12; int r = 2 + k / 25; for (int j = Math.Max(0, k - r); j <= Math.Min(K - 1, k + r); j++) { n += b.num[j]; d += b.den[j]; } b.C[k] = n / d; }
            b.Ready = true; b.State = 2;
        }
        public string Debug() { var t = ""; for (int b = 0; b < Bands; b++) t += lo[b] * 47 + ":" + (BandSnr(b) / thr[b]).ToString("0.00") + "(" + thr[b].ToString("0") + ") "; return t; }
        double BandSnr(int b) { double p = 0, q = 1e-20; for (int k = lo[b]; k <= hi[b]; k++) { p += pw[k]; q += noise[k]; } return p / q; }

        void LearnStep()
        {
            int f = learnFrame++ - Skip; if (f < 0) return;
            if (f == 0) { Array.Clear(acc, 0, K); Array.Clear(sub, 0, sub.Length); }
            if (f == 0) lpk = 0; lpk = Math.Max(lpk, hopPeak); double e = 0; for (int k = 0; k < K; k++) { acc[k] += pw[k]; if (k >= 2 && k < 220) e += pw[k]; }
            sub[f / Sub] += e;
            for (int b = 0; b < Bands; b++) { double p = 0; for (int k = lo[b]; k <= hi[b]; k++) p += pw[k]; learnBands[f][b] = p; }
            LearnProgress = (f + 1) / (float)Learn;
            if (f + 1 < Learn) return;
            int m = Learn / Sub; double mx = 0; for (int i = 0; i < m; i++) mx = Math.Max(mx, sub[i]);
            Array.Sort(sub, 0, m); if (mx > 3 * sub[m / 2] || mx > 5 * sub[1]) { LearnState = 3; return; } // alguem tocou durante a medicao
            Array.Copy(acc, 8, sort, 0, 192); Array.Sort(sort); if (sort[191] > 100 * sort[96]) { LearnState = 3; return; } // corda soando = pico isolado no espectro
            peak = lpk;
            for (int k = 0; k < K; k++) { int a = k > 0 ? k - 1 : 1, b = k < K - 1 ? k + 1 : K - 2; noise[k] = (0.25 * acc[a] + 0.5 * acc[k] + 0.25 * acc[b]) / Learn + 1e-18; }
            for (int b = 0; b < Bands; b++)
            {
                double q = 1e-20, top = 0; for (int k = lo[b]; k <= hi[b]; k++) q += noise[k];
                for (int i = 0; i < Learn; i++) top = Math.Max(top, learnBands[i][b] / q);
                thr[b] = Math.Max(3, top * 1.7);
            }
            HasProfile = true; LearnState = 2;
        }

        void Design()
        {
            for (int k = 0; k < K; k++) { double v = Math.Log(g[k]); re[k] = v; im[k] = 0; if (k > 0 && k < N / 2) { re[N - k] = v; im[N - k] = 0; } }
            fft.Inverse(re, im);
            for (int i = 0; i < N; i++) { im[i] = 0; if (i > 0 && i < N / 2) re[i] *= 2; else if (i > N / 2) re[i] = 0; }
            fft.Forward(re, im);
            for (int i = 0; i < N; i++) { double m = Math.Exp(re[i]), p = im[i]; re[i] = m * Math.Cos(p); im[i] = m * Math.Sin(p); }
            fft.Inverse(re, im);
            var t = old; old = fir; fir = t;
            for (int i = 0; i < L; i++) { double w = i < 384 ? 1 : 0.5 + 0.5 * Math.Cos(Math.PI * (i - 384) / 128); fir[i] = (float)(re[i] * w); }
        }
    }

    sealed class Comb { readonly float[] b; int p; float s; public Comb(int n) { b = new float[n]; } public float Run(float x, float fb, float damp) { float y = b[p]; s = y * (1 - damp) + s * damp; b[p] = x + s * fb; if (++p == b.Length) p = 0; return y; } }
    sealed class AllPass { readonly float[] b; int p; public AllPass(int n) { b = new float[n]; } public float Run(float x) { float d = b[p], y = d - x; b[p] = x + d * 0.5f; if (++p == b.Length) p = 0; return y; } }
    sealed class Reverb
    {
        static readonly int[] C = { 1215, 1293, 1390, 1476, 1548, 1623, 1695, 1760 }, A = { 605, 480, 371, 245 };
        readonly Comb[] c = new Comb[8]; readonly AllPass[] a = new AllPass[4];
        public Reverb(int spread) { for (int i = 0; i < 8; i++) c[i] = new Comb(C[i] + spread); for (int i = 0; i < 4; i++) a[i] = new AllPass(A[i] + spread); }
        public float Run(float x) { float y = 0; for (int i = 0; i < 8; i++) y += c[i].Run(x, 0.80f, 0.35f); for (int i = 0; i < 4; i++) y = a[i].Run(y); return y; }
    }

    // Acha em qual lado do cabo esta o violao. O normal e o esquerdo; so troca se o direito tiver som que varia
    // (12 dB acima do proprio piso) e o esquerdo nao. Chiado e zumbido constantes de uma entrada vazia nao enganam.
    public sealed class SidePicker
    {
        readonly double lpk, enk, up, wait; double la, lb, el, er, ml = 1e9, mr = 1e9, n; bool right;
        public SidePicker(double rate) { lpk = 6283 / rate; enk = 5 / rate; up = 1 + 0.07 / rate; wait = rate; }
        public void Add(float a, float b)
        {
            la += (a - la) * lpk; lb += (b - lb) * lpk; el += (la * la - el) * enk; er += (lb * lb - er) * enk;
            if (n < wait) { n++; return; }
            ml = Math.Min(el, ml * up); mr = Math.Min(er, mr * up);
        }
        public bool Decide()
        {
            if (n < wait) return right;
            if (!right && er > 16 * el && er > 16 * mr && er > 1e-6) right = true; else if (right && el > er && el > 16 * ml && el > 1e-6) right = false;
            return right;
        }
    }

    public sealed class Chain
    {
        public readonly Denoiser Noise = new Denoiser();
        public volatile float Bass, Mid, Treble, Comp, Width, Room, Volume;  // dB, dB, dB, 0..100 x3, dB
        public volatile bool Bypass;                                         // "som original", para comparar
        public volatile float PeakIn, PeakOut;
        readonly Biquad hp1 = new Biquad(), hp2 = new Biquad(), eqB = new Biquad(), eqM = new Biquad(), eqT = new Biquad();
        readonly Biquad[] hum = new Biquad[10]; float cb = 99, cm = 99, ct = 99;
        readonly Reverb rl = new Reverb(0), rr = new Reverb(23); readonly float[] dl = new float[1024]; int dp;
        double env, gain = 1, lim = 1; int warm;
        readonly float[] plain = new float[16384]; long pw0; // sem zumbido, mas antes do redutor: e o que o afinador escuta
        public void CopyPlain(float[] o) { long w = System.Threading.Volatile.Read(ref pw0); for (int i = 0; i < o.Length; i++) o[i] = plain[(w - o.Length + i) & 16383]; }
        readonly float[] clean = new float[4096]; long cw; // ultimas amostras limpas, usadas como referencia pelo filtro de vazamento
        internal void CopyClean(double[] o, int n) { long w = System.Threading.Volatile.Read(ref cw); for (int i = 0; i < n; i++) o[i] = clean[(w - n + i) & 4095]; }
        readonly AllPass d1 = new AllPass(113), d2 = new AllPass(337);

        public Chain()
        {
            hp1.HighPass(50, 0.541); hp2.HighPass(50, 1.307);
            for (int i = 0; i < hum.Length; i++) { hum[i] = new Biquad(); hum[i].Notch(60 * (i + 1), i == 0 ? 20 : 35); } // rede de 60 Hz e harmonicos
        }

        public void Process(float[] x, int n, float[] l, float[] r)
        {
            if (Bass != cb) { cb = Bass; eqB.Shelf(150, cb, false); }
            if (Mid != cm) { cm = Mid; eqM.Peak(800, 0.8, cm); }
            if (Treble != ct) { ct = Treble; eqT.Shelf(4500, ct, true); }
            bool by = Bypass; float pi = PeakIn, po = PeakOut; double vol = Math.Pow(10, Volume / 20);
            for (int i = 0; i < n; i++)
            {
                float v = x[i]; pi = Math.Max(pi, Math.Abs(v)); l[i] = v;
                double y = hp2.Run(hp1.Run(v + 1e-15)); for (int h = 0; h < hum.Length; h++) y = hum[h].Run(y);
                x[i] = (float)y; plain[(pw0 + i) & 16383] = (float)y;
            }
            System.Threading.Volatile.Write(ref pw0, pw0 + n); Noise.Process(x, n); long q = cw; for (int i = 0; i < n; i++) clean[(q + i) & 4095] = x[i]; System.Threading.Volatile.Write(ref cw, q + n);
            double c = Comp / 100, th = -14 - 18 * c, slope = 1 - 1 / (1 + 3 * c), mk = Math.Pow(10, -th * slope * 0.35 / 20);
            float w = Width / 100f * 0.7f, room = Room / 100f;
            for (int i = 0; i < n; i++)
            {
                double y = eqT.Run(eqM.Run(eqB.Run(x[i] + 1e-15)));
                double a = Math.Abs(y); env += (a - env) * (a > env ? 0.004 : 0.00017);
                if (c > 0) { double db = 20 * Math.Log10(env + 1e-9) + 3; y *= mk * (db > th ? Math.Pow(10, (th - db) * slope / 20) : 1); }
                float m = (float)y, L = m, R = m;
                dl[dp] = m; float d = d2.Run(d1.Run(dl[(dp - 480) & 1023])); dp = (dp + 1) & 1023; // lado = copia difusa ~10 ms; some ao somar em mono
                L += d * w; R -= d * w;
                float wl = rl.Run(m * 0.02f + 1e-15f), wr = rr.Run(m * 0.02f + 1e-15f); L += wl * room * 2; R += wr * room * 2;
                if (by) { L = R = l[i]; }
                gain += (vol - gain) * 0.002; double gl = L * gain, gr = R * gain;
                double pk = Math.Max(Math.Abs(gl), Math.Abs(gr)) * lim; if (pk > 0.94) lim *= 0.94 / pk; else lim += (1 - lim) * 0.0002; // limitador: nunca estoura
                double st = warm < 9600 ? Math.Max(0, warm++ - 4800) / 4800.0 : 1;
                l[i] = (float)(gl * lim * st); r[i] = (float)(gr * lim * st);
                po = Math.Max(po, Math.Max(Math.Abs(l[i]), Math.Abs(r[i])));
            }
            PeakIn = pi; PeakOut = po;
        }
    }

    // Reamostragem por sinc: converte a taxa da placa e compensa a diferenca entre os relogios das duas placas.
    public sealed class Sinc
    {
        public readonly int Taps; const int Ph = 256; readonly float[] t;
        public Sinc(double step)
        {
            double fc = step > 1 ? 1 / step : 1; Taps = ((int)Math.Ceiling(24 / fc) + 3) & ~3; fc *= step > 1 ? 0.88 : 0.94;
            t = new float[(Ph + 1) * Taps]; double i0 = Bessel(7);
            for (int p = 0; p <= Ph; p++)
            {
                double sum = 0;
                for (int i = 0; i < Taps; i++)
                {
                    double x = i - (Taps / 2 - 1) - p / (double)Ph, u = x / (Taps / 2.0), w = Math.Abs(u) >= 1 ? 0 : Bessel(7 * Math.Sqrt(1 - u * u)) / i0;
                    double v = (x == 0 ? fc : Math.Sin(Math.PI * fc * x) / (Math.PI * x)) * w; t[p * Taps + i] = (float)v; sum += v;
                }
                for (int i = 0; i < Taps; i++) t[p * Taps + i] = (float)(t[p * Taps + i] / sum);
            }
        }
        static double Bessel(double x) { double s = 1, k = 1; for (int i = 1; i < 30; i++) { k *= (x / (2 * i)) * (x / (2 * i)); s += k; } return s; }
        // ponto = i0 + frac; usa amostras i0-(Taps/2-1) .. i0+Taps/2
        public unsafe float At(float[] buf, int mask, long i0, double frac)
        {
            double fp = frac * Ph; int p = (int)fp; float f = (float)(fp - p), s = 0; long st = i0 - (Taps / 2 - 1);
            fixed (float* h = &t[p * Taps], b = buf) { float* h2 = h + Taps; for (int i = 0; i < Taps; i++) s += b[(st + i) & mask] * (h[i] + (h2[i] - h[i]) * f); }
            return s;
        }
    }
}
