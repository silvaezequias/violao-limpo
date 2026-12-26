// Afinador: mede a altura da nota e mostra o quanto falta para a corda ficar afinada.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ViolaoLimpo
{
    // Autocorrelacao normalizada (McLeod): acha o periodo da corda e refina usando varios periodos seguidos.
    public sealed class Pitch
    {
        public const int N = 8192; const int F = 2 * N; readonly Fft fft = new Fft(F); readonly double[] re = new double[F], im = new double[F], x = new double[N], nd = new double[N / 2]; readonly List<double> last = new List<double>(); int odd;
        // devolve Hz, ou 0 se nao houver uma nota clara
        public double Measure(float[] s)
        {
            Biquad a = new Biquad(), b = new Biquad(); a.LowPass(900, 0.707); b.LowPass(900, 0.707); double e = 0; for (int i = 0; i < N; i++) { x[i] = b.Run(a.Run(s[i])); if (i >= 400) e += x[i] * x[i]; }
            if (e / N < 1e-7) return 0; // abaixo de -70 dB
            Array.Clear(re, 0, F); Array.Clear(im, 0, F); for (int i = 0; i < 400; i++) x[i] = 0; Array.Copy(x, re, N); fft.Forward(re, im); for (int i = 0; i < F; i++) { re[i] = re[i] * re[i] + im[i] * im[i]; im[i] = 0; } fft.Inverse(re, im);
            double m = 2 * re[0]; int max = nd.Length; for (int t = 0; t < max; t++) { nd[t] = m > 1e-12 ? 2 * re[t] / m : 0; m -= x[N - 1 - t] * x[N - 1 - t] + (t < N ? x[t] * x[t] : 0); }
            int lo = 48000 / 700, hi = 48000 / 64, k = 0; while (k < hi && nd[k] > 0) k++; double best = 0; for (int t = Math.Max(k, lo); t <= hi; t++) if (nd[t] > nd[t - 1] && nd[t] >= nd[t + 1] && nd[t] > best) best = nd[t]; if (best < 0.85) return 0;
            int p = 0; for (int t = Math.Max(k, lo); t <= hi; t++) if (nd[t] > nd[t - 1] && nd[t] >= nd[t + 1] && nd[t] > 0.9 * best) { p = t; break; } if (p == 0) return 0;
            double per = Peak(p); for (int q = 2; q * per < max - 4 && q <= 12; q++) { int c = (int)Math.Round(q * per), z = c; for (int t = c - 3; t <= c + 3; t++) if (nd[t] > nd[z]) z = t; if (nd[z] < 0.8 || z == c - 3 || z == c + 3) break; per = Peak(z) / q; }
            return 48000 / per;
        }
        double Peak(int t) { double a = nd[t - 1], b = nd[t], c = nd[t + 1], d = a - 2 * b + c; return Math.Abs(d) < 1e-12 ? t : t + 0.5 * (a - c) / d; }
        // leitura estavel: mediana das ultimas medidas; ignora um tropeco isolado
        public double Track(float[] s)
        {
            double f = Measure(s); if (f <= 0) { last.Clear(); return 0; } if (last.Count > 0 && Math.Abs(Cents(f, Mid())) > 80) { if (++odd < 2) return Mid(); last.Clear(); } odd = 0; last.Add(f); if (last.Count > 5) last.RemoveAt(0); return last.Count < 2 ? 0 : Mid();
        }
        double Mid() { var l = last.OrderBy(v => v).ToList(); return l.Count % 2 == 1 ? l[l.Count / 2] : (l[l.Count / 2] + l[l.Count / 2 - 1]) / 2; }
        public static double Cents(double f, double target) { return 1200 * Math.Log(f / target, 2); }
        public static double Hz(int midi) { return 440 * Math.Pow(2, (midi - 69) / 12.0); }
    }

    sealed class Gauge : FrameworkElement
    {
        double shown; public double Cents; public bool Live, Good; public string Note = "";
        public Gauge() { Height = 236; }
        public void Step() { shown += ((Live ? Math.Max(-50, Math.Min(50, Cents)) : 0) - shown) * 0.3; InvalidateVisual(); }
        Brush B(string n) { return (Brush)FindResource(n); }
        static StreamGeometry Arc(Point c, double r, double a, double b) { var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(P(c, r, a), false, false); x.ArcTo(P(c, r, b), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false); } g.Freeze(); return g; }
        static Point P(Point c, double r, double cents) { double t = cents / 50 * 62 * Math.PI / 180; return new Point(c.X + r * Math.Sin(t), c.Y - r * Math.Cos(t)); }
        void T(DrawingContext d, string s, double size, FontWeight w, Brush b, Point p) { var f = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, w, FontStretches.Normal), size, b); d.DrawText(f, new Point(p.X - f.Width / 2, p.Y - f.Height / 2)); }
        protected override void OnRender(DrawingContext d)
        {
            var c = new Point(ActualWidth / 2, 222); const double r = 196; Brush ok = B("Good"), line = B("Line"), soft = B("Soft"), text = B("Text");
            d.DrawGeometry(null, new Pen(line, 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, -50, 50)); d.DrawGeometry(null, new Pen(ok, 10), Arc(c, r, -5, 5));
            for (int t = -50; t <= 50; t += 10) d.DrawLine(new Pen(t == 0 ? ok : soft, t == 0 ? 3 : 1.5), P(c, r - 12, t), P(c, r - (t == 0 ? 28 : 21), t));
            T(d, "grave", 14, FontWeights.Normal, soft, P(c, r + 36, -45)); T(d, "aguda", 14, FontWeights.Normal, soft, P(c, r + 36, 45));
            var hand = Live ? (Good ? ok : B("Accent")) : line; d.DrawLine(new Pen(hand, 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, P(c, 92, shown), P(c, r - 6, shown));
            d.DrawEllipse(Good && Live ? ok : B("Field"), null, new Point(c.X, c.Y - 44), 48, 48); T(d, Note, 44, FontWeights.SemiBold, Good && Live ? B("Card") : Live ? text : soft, new Point(c.X, c.Y - 46));
        }
    }

    sealed class TunerBox
    {
        static readonly string[] Letters = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" }, Names = { "Dó", "Dó#", "Ré", "Ré#", "Mi", "Fá", "Fá#", "Sol", "Sol#", "Lá", "Lá#", "Si" };
        static readonly string[] TuneNames = { "Padrão (Mi Lá Ré Sol Si Mi)", "Meio tom abaixo", "Um tom abaixo", "Ré na 6ª corda (Drop D)", "Sol aberto", "Ré aberto" };
        static readonly int[][] Tunes = { new[] { 40, 45, 50, 55, 59, 64 }, new[] { 39, 44, 49, 54, 58, 63 }, new[] { 38, 43, 48, 53, 57, 62 }, new[] { 38, 45, 50, 55, 59, 64 }, new[] { 38, 43, 50, 55, 59, 62 }, new[] { 38, 45, 50, 54, 57, 62 } };
        public readonly Grid View = new Grid(); readonly Gauge gauge = new Gauge(); readonly TextBlock say, info; readonly UniformGrid row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 18, 0, 14) }; readonly CheckBox auto; readonly ToggleButton[] bt = new ToggleButton[6]; readonly TextBlock[] mark = new TextBlock[6]; readonly bool[] done = new bool[6];
        readonly Pitch pitch = new Pitch(); readonly float[] buf = new float[Pitch.N]; int[] notes; int cur = -1, steady, wrong, silent = 99, ticks; public Func<float[], bool> Read = null; public Func<string> Trouble = null; public readonly Button Close;
        static T St<T>(T e, string style) where T : FrameworkElement { e.SetResourceReference(FrameworkElement.StyleProperty, style); return e; }

        public TunerBox(int tune, Action<int> saveTune, Action close)
        {
            var shade = new Border { Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)) }; shade.MouseLeftButtonDown += delegate { close(); }; View.Children.Add(shade);
            var card = new Border { Width = 640, CornerRadius = new CornerRadius(16), Padding = new Thickness(26, 20, 26, 22), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; card.SetResourceReference(Border.BackgroundProperty, "Card"); View.Children.Add(card); var sp = new StackPanel(); card.Child = sp;
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 22) }; sp.Children.Add(top); Close = St(new Button { Content = "\uE711", ToolTip = "Fechar (Esc)" }, "Ico"); Close.Click += delegate { close(); }; DockPanel.SetDock(Close, Dock.Right); top.Children.Add(Close);
            var pick = new ComboBox { Width = 262, Margin = new Thickness(0, 0, 12, 0), ToolTip = "Afinação" }; foreach (var n in TuneNames) pick.Items.Add(n); System.Windows.Automation.AutomationProperties.SetName(pick, "Afinação"); DockPanel.SetDock(pick, Dock.Right); top.Children.Add(pick); top.Children.Add(new TextBlock { Text = "Afinador", FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(gauge); say = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 14, 0, 2), TextWrapping = TextWrapping.Wrap }; sp.Children.Add(say); info = St(new TextBlock { TextAlignment = TextAlignment.Center, Margin = new Thickness(0) }, "L"); info.FontSize = 14; sp.Children.Add(info); sp.Children.Add(row);
            auto = new CheckBox { Content = "Achar a corda sozinho", IsChecked = true, HorizontalAlignment = HorizontalAlignment.Center }; auto.Click += delegate { if (auto.IsChecked == false && cur < 0) cur = 0; steady = wrong = 0; Paint(); }; sp.Children.Add(auto);
            if (tune < 0 || tune >= Tunes.Length) tune = 0; pick.SelectedIndex = tune; pick.SelectionChanged += delegate { saveTune(pick.SelectedIndex); Use(pick.SelectedIndex); }; Use(tune);
        }
        void Use(int t)
        {
            notes = Tunes[t]; row.Children.Clear(); cur = auto.IsChecked == true ? -1 : 0; steady = wrong = 0; Array.Clear(done, 0, 6);
            for (int n = 0; n < 6; n++)
            {
                int k = n; var p = new StackPanel(); var b = St(new ToggleButton { Content = Letters[notes[n] % 12], ToolTip = "Afinar só esta corda" }, "Round"); b.Width = b.Height = 46; b.FontFamily = new FontFamily("Segoe UI"); b.FontWeight = FontWeights.SemiBold; b.SetResourceReference(FrameworkElement.TagProperty, "Accent"); System.Windows.Automation.AutomationProperties.SetName(b, (6 - n) + "ª corda, " + Names[notes[n] % 12]);
                b.Click += delegate { auto.IsChecked = false; cur = k; steady = wrong = 0; Paint(); }; bt[n] = b; p.Children.Add(b); mark[n] = St(new TextBlock { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0) }, "L"); p.Children.Add(mark[n]); row.Children.Add(p);
            }
            Paint();
        }
        void Paint() { for (int n = 0; n < 6; n++) { bt[n].IsChecked = n == cur || done[n]; bt[n].SetResourceReference(FrameworkElement.TagProperty, done[n] ? "Good" : "Accent"); bt[n].Opacity = n == cur || cur < 0 ? 1 : 0.75; string s = (6 - n) + "ª " + Names[notes[n] % 12] + (done[n] ? "\n✓ afinada" : "\n "); if (mark[n].Text != s) mark[n].Text = s; } }
        static string N1(double v) { return v.ToString("0.0", CultureInfo.GetCultureInfo("pt-BR")); }

        public void Tick()
        {
            gauge.Step(); if (ticks++ % 2 != 0) return; double f = Read(buf) ? pitch.Track(buf) : 0;
            if (f <= 0)
            {
                if (++silent < 22) return; // a ultima leitura fica na tela por ~1,5 s
                gauge.Live = gauge.Good = false; string bad = Trouble(); if (auto.IsChecked == true && cur >= 0) { cur = -1; Paint(); } gauge.Note = cur >= 0 ? Letters[notes[cur] % 12] : ""; bool all = done.All(z => z); say.Text = bad != null ? "Sem som do violão" : all ? "Violão afinado!" : cur >= 0 ? "Toque a " + (6 - cur) + "ª corda" : "Toque uma corda"; info.Text = bad ?? (all ? "Todas as cordas estão no tom certo." : "Uma de cada vez, deixando soar."); return;
            }
            silent = 0; if (auto.IsChecked == true) { int near = 0; for (int n = 1; n < 6; n++) if (Math.Abs(Pitch.Cents(f, Pitch.Hz(notes[n]))) < Math.Abs(Pitch.Cents(f, Pitch.Hz(notes[near])))) near = n; if (near != cur) { cur = near; steady = wrong = 0; } }
            double hz = Pitch.Hz(notes[cur]), c = Pitch.Cents(f, hz); bool good = Math.Abs(c) <= 5; gauge.Cents = c; gauge.Live = true; gauge.Good = good; gauge.Note = Letters[notes[cur] % 12];
            if (good) { wrong = 0; if (++steady >= 7) done[cur] = true; } else { steady = 0; if (Math.Abs(c) > 10 && ++wrong >= 7) done[cur] = false; }
            say.Text = good ? "Afinada!" : c < 0 ? (c < -50 ? "Muito grave: aperte a corda" : c < -15 ? "Grave: aperte a corda" : "Quase: aperte só um pouco") : c > 50 ? "Muito aguda: afrouxe a corda" : c > 15 ? "Aguda: afrouxe a corda" : "Quase: afrouxe só um pouco";
            info.Text = (6 - cur) + "ª corda, " + Names[notes[cur] % 12] + ".  Agora " + N1(f) + " Hz, o certo é " + N1(hz) + " Hz."; Paint();
        }
        public string Report() { return say.Text + " | " + info.Text + " | " + string.Join("", done.Select(z => z ? "1" : "0").ToArray()); }
    }
}
