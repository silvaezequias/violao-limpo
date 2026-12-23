using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ViolaoLimpo
{
    // Icone do instrumento com o nivel do som em volta.
    public sealed class Picture : FrameworkElement
    {
        public string Kind = "violao"; public Color Tint; public bool Ring = true; double level = -70; bool clip;
        static readonly Typeface G = new Typeface("Segoe Fluent Icons, Segoe MDL2 Assets"); static readonly Geometry Guitar;
        public static readonly string[] Kinds = { "violao", "microfone", "fone", "teclado", "outro" }, KindNames = { "Violão", "Microfone", "Fone com microfone", "Teclado", "Outro som" };
        static Picture()
        {
            var body = Geometry.Parse("M32,29 C25,26 19.5,30 20.5,36 C21,39 21.5,40.5 19,43.5 C13,50 17,62 32,62 C47,62 51,50 45,43.5 C42.5,40.5 43,39 43.5,36 C44.5,30 39,26 32,29 Z M30.2,6 H33.8 V31 H30.2 Z M28,0 H36 L35,8 H29 Z M25.5,1.5 H28 V3.3 H25.5 Z M26,5 H28.4 V6.8 H26 Z M36,1.5 H38.5 V3.3 H36 Z M35.6,5 H38 V6.8 H35.6 Z");
            var solid = Geometry.Combine(body.GetFlattenedPathGeometry(0.05, ToleranceType.Absolute), Geometry.Empty, GeometryCombineMode.Union, null); var nz = body.GetFlattenedPathGeometry(0.05, ToleranceType.Absolute); nz.FillRule = FillRule.Nonzero;
            var cut = new GeometryGroup(); cut.Children.Add(new EllipseGeometry(new Point(32, 41), 4.6, 4.6)); cut.Children.Add(new RectangleGeometry(new Rect(25.5, 52, 13, 2.4), 1, 1));
            var g = Geometry.Combine(nz, cut, GeometryCombineMode.Exclude, new RotateTransform(40, 32, 32)); g.Freeze(); Guitar = g;
        }
        public void Set(double db, bool clipping) { db = Math.Max(-60, Math.Min(0, db)); if (Math.Abs(db - level) < 0.4 && clip == clipping) return; level = db; clip = clipping; InvalidateVisual(); }
        protected override void OnRender(DrawingContext d)
        {
            double s = Math.Min(ActualWidth, ActualHeight), c = s / 2; var o = new Point(ActualWidth / 2, ActualHeight / 2); var t = new SolidColorBrush(Tint); d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            double inner = Ring ? c - 9 : c; d.DrawEllipse(new SolidColorBrush(Color.FromArgb(36, Tint.R, Tint.G, Tint.B)), null, o, inner, inner);
            if (Ring)
            {
                d.DrawEllipse(null, new Pen((Brush)FindResource("Line"), 4), o, c - 3, c - 3); double a = (level + 60) / 60 * 359.9;
                if (a > 1) { double r = c - 3, q = (a - 90) * Math.PI / 180; var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new Point(o.X, o.Y - r), false, false); x.ArcTo(new Point(o.X + r * Math.Cos(q), o.Y + r * Math.Sin(q)), new Size(r, r), 0, a > 180, SweepDirection.Clockwise, true, false); } d.DrawGeometry(null, new Pen(clip ? (Brush)FindResource("Rec") : t, 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g); }
            }
            if (Kind == "violao") { double k = inner * 1.35 / 64; d.PushTransform(new TranslateTransform(o.X - 32 * k, o.Y - 32 * k)); d.PushTransform(new ScaleTransform(k, k)); d.DrawGeometry(t, null, Guitar); d.Pop(); d.Pop(); return; }
            string gl = Kind == "microfone" ? "\uE720" : Kind == "fone" ? "\uE95B" : Kind == "teclado" ? "\uE8D6" : "\uE995"; var f = new FormattedText(gl, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, G, inner * 0.95, t); d.DrawText(f, new Point(o.X - f.Width / 2, o.Y - f.Height / 2));
        }
    }

    public sealed class TimelineView : FrameworkElement
    {
        public const double Lane = 72, Ruler = 28; public Timeline Line; public double PxPerSec = 40, Left; public Clip Selected; public event Action Changed, Scrolled; public event Action<double> ZoomBy;
        Clip grab, ghost; int mode; double downX; bool moved;
        public TimelineView() { Focusable = false; ClipToBounds = true; }
        double X(long f) { return (f / 48000.0 - Left) * PxPerSec; } long F(double x) { return Math.Max(0, (long)((x / PxPerSec + Left) * 48000)); }
        static Color C(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        protected override Size MeasureOverride(Size a) { return new Size(0, Ruler + Math.Max(1, Line == null ? 1 : Line.Tracks.Count) * Lane); }
        FormattedText T(string s, double size, Brush b) { return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, b); }

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight; if (Line == null || w < 2) return; Brush soft = (Brush)FindResource("Soft"), line = (Brush)FindResource("Line"), bg = (Brush)FindResource("Bg"), text = (Brush)FindResource("Text"); var pen = new Pen(line, 1);
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            double st = new[] { 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600 }.FirstOrDefault(s => s * PxPerSec > 70); if (st == 0) st = 1200;
            for (int i = 0; i < Line.Tracks.Count; i++) d.DrawRoundedRectangle(bg, null, new Rect(0, Ruler + i * Lane + 3, w + 10, Lane - 6), 6, 6);
            for (double s = Math.Floor(Left / st) * st; (s - Left) * PxPerSec < w; s += st) { double x = Math.Round((s - Left) * PxPerSec) + 0.5; if (x < 0) continue; d.DrawLine(pen, new Point(x, Ruler - 7), new Point(x, h)); d.DrawText(T((int)(s / 60) + ":" + (s % 60).ToString(st < 1 ? "00.0" : "00", CultureInfo.InvariantCulture).Replace('.', ','), 12, soft), new Point(x + 5, 4)); }
            foreach (var c0 in Line.Clips)
            {
                var c = c0 == grab && ghost != null ? ghost : c0; int i = Line.Tracks.IndexOf(c.T); if (i < 0) continue;
                Block(d, i, c.Start, c.Length, C(c.T.Color), c.W.Peaks, c.W.Peaks == null ? 0 : c.W.Peaks.Length, c.Offset, c0 == Selected, c.T.Mute, w);
            }
            foreach (var t in Line.Takes) { int i = Line.Tracks.IndexOf(t.T); if (i >= 0) Block(d, i, t.Start, (long)t.Count * WavMap.PeakBin, C("#D9304C"), t.Peaks, t.Count, 0, false, false, w); }
            if (Line.Clips.Length == 0 && Line.Takes.Length == 0) { var m = T("Aperte Gravar e toque. Cada entrada marcada para gravar vira uma faixa aqui.", 14, soft); d.DrawText(m, new Point(24, Ruler + Lane / 2 - m.Height / 2)); }
        }
        void Block(DrawingContext d, int lane, long start, long len, Color c, float[] pk, int count, long off, bool sel, bool mute, double w)
        {
            double x0 = X(start), x1 = X(start + len); if (x1 < 0 || x0 > w) return; double y = Ruler + lane * Lane + 4, hh = Lane - 8, mid = y + hh / 2; byte al = (byte)(mute ? 22 : 52); var r = new Rect(x0, y, Math.Max(2, x1 - x0), hh);
            d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(al, c.R, c.G, c.B)), sel ? new Pen(new SolidColorBrush(c), 2) : null, r, 6, 6); if (pk == null) return;
            int a = (int)Math.Max(0, x0), b = (int)Math.Min(w, x1); double bins = 48000.0 / PxPerSec / WavMap.PeakBin; if (b - a < 2) return; var up = new List<Point>(b - a); 
            for (int x = a; x < b; x++) { double k = ((x - x0) * 48000 / PxPerSec + off) / WavMap.PeakBin; int k0 = (int)k, k1 = Math.Max(k0 + 1, (int)(k + bins)); float m = 0; for (int j = k0; j < k1 && j < count; j++) if (j >= 0 && pk[j] > m) m = pk[j]; up.Add(new Point(x, Math.Max(0.6, Math.Pow(m, 0.6) * (hh / 2 - 4)))); }
            var g = new StreamGeometry(); using (var s = g.Open()) { s.BeginFigure(new Point(up[0].X, mid - up[0].Y), true, true); s.PolyLineTo(up.Select(p => new Point(p.X, mid - p.Y)).ToArray(), false, false); up.Reverse(); s.PolyLineTo(up.Select(p => new Point(p.X, mid + p.Y)).ToArray(), false, false); } g.Freeze();
            d.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(mute ? 90 : 235), c.R, c.G, c.B)), null, g);
        }
        Clip Hit(Point p) { int i = (int)Math.Floor((p.Y - Ruler) / Lane); if (p.Y < Ruler || i < 0 || i >= Line.Tracks.Count) return null; return Line.Clips.LastOrDefault(c => c.T == Line.Tracks[i] && p.X >= X(c.Start) - 3 && p.X <= X(c.End) + 3); }
        int Edge(Clip c, double x) { if (X(c.End) - X(c.Start) < 24) return 1; return Math.Abs(x - X(c.Start)) < 7 ? 2 : Math.Abs(x - X(c.End)) < 7 ? 3 : 1; }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Line.Recording) return; var p = e.GetPosition(this); CaptureMouse(); downX = p.X; moved = false; grab = Hit(p); ghost = null; Selected = grab; mode = grab == null ? 0 : Edge(grab, p.X); if (grab == null) Line.Pos = F(p.X); InvalidateVisual(); if (Changed != null) Changed(); e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this); if (!IsMouseCaptured) { var h = Line.Recording ? null : Hit(p); Cursor = h == null ? Cursors.Arrow : Edge(h, p.X) == 1 ? Cursors.Hand : Cursors.SizeWE; return; }
            if (grab == null) { Line.Pos = F(p.X); return; } if (!moved && Math.Abs(p.X - downX) < 4) return; moved = true; long dx = (long)((p.X - downX) / PxPerSec * 48000);
            if (mode == 1) ghost = new Clip(grab.T, grab.W, Math.Max(0, grab.Start + dx), grab.Offset, grab.Length);
            else if (mode == 2) { dx = Math.Max(Math.Max(-grab.Offset, -grab.Start), Math.Min(grab.Length - 4800, dx)); ghost = new Clip(grab.T, grab.W, grab.Start + dx, grab.Offset + dx, grab.Length - dx); }
            else ghost = new Clip(grab.T, grab.W, grab.Start, grab.Offset, Math.Max(4800, grab.Length + dx));
            InvalidateVisual();
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return; var g = grab; var n = ghost; grab = ghost = null; ReleaseMouseCapture(); if (g != null && moved && n != null) { Selected = n; Line.Replace(g, n); } else if (g != null) Line.Pos = F(e.GetPosition(this).X); InvalidateVisual(); if (Changed != null) Changed();
        }
        protected override void OnLostMouseCapture(MouseEventArgs e) { grab = ghost = null; InvalidateVisual(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e) { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { if (ZoomBy != null) ZoomBy(e.Delta / 120.0 * 5); } else { Left = Math.Max(0, Left - e.Delta / 120.0 * 60 / PxPerSec); InvalidateVisual(); if (Scrolled != null) Scrolled(); } e.Handled = true; }
    }
    public sealed class Playhead : FrameworkElement
    {
        public TimelineView V; double x = -1; public Playhead() { IsHitTestVisible = false; }
        public void Refresh() { double n = (V.Line.Pos / 48000.0 - V.Left) * V.PxPerSec; if (Math.Abs(n - x) > 0.3) { x = n; InvalidateVisual(); } }
        protected override void OnRender(DrawingContext d) { if (x < 0) return; var b = (Brush)FindResource(V.Line.Recording ? "Rec" : "Text"); d.DrawRectangle(b, null, new Rect(Math.Round(x) - 1, 14, 2, Math.Max(0, ActualHeight - 14))); d.DrawGeometry(b, null, Geometry.Parse(string.Format(CultureInfo.InvariantCulture, "M{0},14 h14 l-7,9 Z", Math.Round(x) - 7))); }
    }
}
