using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("Violão Limpo")]
[assembly: AssemblyProduct("Violão Limpo")]
[assembly: AssemblyVersion("2.2.1.0")]

namespace ViolaoLimpo
{
    sealed class Config
    {
        readonly string file; readonly Dictionary<string, string> d = new Dictionary<string, string>();
        public Config(string f) { file = f; if (f != null) try { foreach (var l in File.ReadAllLines(f)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); } } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        public string Get(string k, string v) { string r; return d.TryGetValue(k, out r) ? r : v; }
        public double Num(string k, double v) { double r; return double.TryParse(Get(k, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : v; }
        public bool Yes(string k, bool v) { return Num(k, v ? 1 : 0) != 0; }
        public double[] Array(string k) { var s = Get(k, null); if (string.IsNullOrEmpty(s)) return null; try { return s.Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray(); } catch (FormatException) { return null; } }
        public void Set(string k, string v) { d[k] = v; } public void Set(string k, double v) { d[k] = v.ToString("R", CultureInfo.InvariantCulture); } public void Set(string k, bool v) { d[k] = v ? "1" : "0"; }
        public void Set(string k, double[] v) { d[k] = string.Join(" ", v.Select(x => x.ToString("G9", CultureInfo.InvariantCulture)).ToArray()); }
        public void Drop(string prefix) { foreach (var k in d.Keys.Where(x => x.StartsWith(prefix)).ToArray()) d.Remove(k); }
        public void Save() { if (file == null) return; try { File.WriteAllLines(file, d.Select(x => x.Key + "=" + x.Value).ToArray()); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    sealed class Input // uma entrada na tela
    {
        public string Canal = ""; public Button Chan; // microfone virtual por onde esta entrada sai
        public string Key, Name, Kind, Device; public Color Tint; public readonly Source S = new Source(); public readonly Dictionary<string, Bleed> Bleeds = new Dictionary<string, Bleed>();
        public Border Card; public Picture Pic; public TextBlock TName, Info; public ToggleButton Hear, Arm; public Slider Vol; public string Error; public DateTime Retry; public double Level = -60; public int Clip, Learning; public bool Waiting; public string BleedMsg;
    }

    sealed class Ui
    {
        public readonly Window W; readonly Config cfg; readonly string root; readonly List<Input> ins = new List<Input>(); readonly Timeline line = new Timeline(); Output main; readonly Dictionary<string, Output> chans = new Dictionary<string, Output>(); List<Cable> cables = new List<Cable>(); DateTime retryChan; List<DeviceInfo> mics = new List<DeviceInfo>(), outs = new List<DeviceInfo>();
        readonly DispatcherTimer tick; bool on, loading, background, testing; DateTime retryOut, note; string outError; int ticks, seen = -1; Input open; string mainMode = ""; readonly TimelineView view = new TimelineView(); readonly Playhead head = new Playhead(); Action drawerTick;
        readonly DispatcherTimer leave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        static readonly int[] Bufs = { 128, 256, 480 }; static readonly string[] Tints = { "#0C9A86", "#2F6DEB", "#D65A1F", "#B83E9E", "#5C8F14", "#8A6A00" };
        T F<T>(string n) where T : class { return W.FindName(n) as T; }
        static T Xaml<T>(string n) where T : class { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(n)) return (T)XamlReader.Load(s); }
        StackPanel cards, heads, body; TextBlock status, time; Button rec, play; Border drawer, shade; ComboBox session; ScrollBar scroll; Slider zoom, master; CheckBox pc;

        public Ui(Config c, string folder, bool test)
        {
            cfg = c; root = folder; testing = test; Theme(); Application.Current.Resources.MergedDictionaries.Add(Xaml<ResourceDictionary>("Estilos.xaml")); W = Xaml<Window>("Janela.xaml");
            cards = F<StackPanel>("Cards"); heads = F<StackPanel>("Heads"); body = F<StackPanel>("DrawerBody"); status = F<TextBlock>("Status"); time = F<TextBlock>("Time"); rec = F<Button>("Rec"); play = F<Button>("Play"); drawer = F<Border>("Drawer"); shade = F<Border>("Shade"); session = F<ComboBox>("Session"); scroll = F<ScrollBar>("Scroll"); zoom = F<Slider>("Zoom"); master = F<Slider>("Master"); pc = F<CheckBox>("Pc");
            view.Line = line; head.V = view; F<Grid>("Canvas").Children.Add(view); F<Grid>("Canvas").Children.Add(head); Refresh(); loading = true; master.Value = cfg.Num("mestre", 100); pc.IsChecked = cfg.Num("modo", 0) == 1; zoom.Value = cfg.Num("zoom", 45); loading = false; Zoomed();
            LoadInputs(); BuildCards(); ListSessions(); string last = cfg.Get("sessao", null); if (last != null && Directory.Exists(Path.Combine(root, last))) OpenSession(Path.Combine(root, last)); else EnsureTracks(); ListSessions();

            master.ValueChanged += delegate { cfg.Set("mestre", master.Value); Gains(); }; pc.Click += delegate { cfg.Set("modo", pc.IsChecked == true ? 1 : 0); ApplyOutput(); };
            F<Button>("Prefs").Click += delegate { ShowPrefs(); }; F<Button>("CloseDrawer").Click += delegate { CloseDrawer(); }; shade.MouseLeftButtonDown += delegate { CloseDrawer(); }; F<Button>("Power").Click += delegate { if (on) PowerOff(); else PowerOn(); };
            rec.Click += delegate { ToggleRec(); }; play.Click += delegate { TogglePlay(); }; F<Button>("Home").Click += delegate { line.Pos = 0; view.Left = 0; view.InvalidateVisual(); }; F<Button>("Split").Click += delegate { Split(); }; F<Button>("Del").Click += delegate { Delete(); }; F<Button>("Undo").Click += delegate { line.Undo(); }; F<Button>("Export").Click += delegate { Export(); }; F<Button>("Import").Click += delegate { Import(); };
            zoom.ValueChanged += delegate { Zoomed(); }; view.ZoomBy += delegate(double z) { zoom.Value += z; }; view.Scrolled += Bar; scroll.Scroll += delegate { view.Left = scroll.Value; view.InvalidateVisual(); }; view.SizeChanged += delegate { Bar(); };
            session.SelectionChanged += delegate { if (loading) return; if (line.Recording) { ListSessions(); return; } if (session.SelectedIndex == 0) { line.Clear(); cfg.Set("sessao", ""); EnsureTracks(); } else OpenSession(Path.Combine(root, (string)session.SelectedItem)); view.Selected = null; view.Left = 0; };
            W.PreviewKeyDown += Keys; Application.Current.Deactivated += delegate { background = true; leave.Start(); }; Application.Current.Activated += delegate { background = false; leave.Stop(); ApplyFocus(); }; leave.Tick += delegate { leave.Stop(); ApplyFocus(); };
            line.Start(); tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) }; tick.Tick += delegate { Tick(); }; tick.Start();
            W.Closed += delegate { tick.Stop(); StopRec(); PowerOff(); line.Save(); line.Close(); cfg.Save(); };
        }

        // ---------- aparencia ----------
        void Theme()
        {
            bool dark = cfg.Get("tema", "claro") == "escuro"; var names = new[] { "Bg", "Card", "Field", "Line", "Text", "Soft", "Accent", "OnAccent", "Rec", "Good" };
            var v = dark ? new[] { "#12161D", "#1D232D", "#2B3340", "#434D5C", "#EEF2F8", "#A6B1C2", "#6C95FF", "#0E1420", "#E5455F", "#3FBF7F" } : new[] { "#EAEEF4", "#FFFFFF", "#E9EDF3", "#CBD3DF", "#1A2130", "#586377", "#2457E6", "#FFFFFF", "#D42A47", "#1B8A53" };
            for (int i = 0; i < v.Length; i++) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(v[i])); b.Freeze(); Application.Current.Resources[names[i]] = b; }
        }
        static Color Col(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        void Say(string s) { if (status.Text != s) status.Text = s; } void Note(string s) { Say(s); note = DateTime.Now.AddSeconds(6); }
        static TextBlock Txt(string s, string style) { var t = new TextBlock { Text = s }; t.SetResourceReference(FrameworkElement.StyleProperty, style); return t; }

        // ---------- entradas ----------
        string P(Input i, string k) { return i.Key + "." + k; }
        void Refresh() { try { mics = Devices.List(true); outs = Devices.List(false); if (testing && fakes.Count == 0 && cfg.Yes("teste.cabo", false)) fakes.Add(new Cable { Mic = "ANTIGO", Out = outs.First(x => x.Name.Contains("Digital")).Id, Name = "Iphone", Full = "Iphone (VB-Audio)" }); cables = testing ? fakes : Devices.Cables(mics, outs); } catch (AudioException e) { Note(e.Message); } }
        void LoadInputs()
        {
            var keys = cfg.Get("fontes", null);
            if (keys == null) // primeira vez, ou vindo da versao 1
            {
                var d = mics.FirstOrDefault(x => x.Id == cfg.Get("entrada", null)) ?? mics.FirstOrDefault(x => x.Name.StartsWith("Viol", StringComparison.OrdinalIgnoreCase)) ?? mics.FirstOrDefault(x => x.IsDefault) ?? mics.FirstOrDefault();
                foreach (var k in new[] { "graves", "medios", "agudos", "comp", "abertura", "reverb", "volume", "forca", "silencio", "limpar", "lado" }) if (cfg.Get(k, null) != null) cfg.Set("f1." + k, cfg.Get(k, null));
                cfg.Set("fontes", keys = "f1"); cfg.Set("f1.nome", "Violão"); cfg.Set("f1.tipo", "violao"); cfg.Set("f1.aparelho", d == null ? "" : d.Id); cfg.Set("f1.cor", Tints[0]);
            }
            foreach (var k in keys.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) ins.Add(Make(k));
            if (cfg.Get("canais", null) == null && (cables.Count > 0 || !cfg.Yes("cabo", false))) // ate a 2.1 havia um microfone virtual so, para todas
            {
                if (cfg.Yes("cabo", false)) foreach (var i in ins) if (cfg.Yes(P(i, "enviar"), true)) { i.Canal = cables[0].Mic; cfg.Set(P(i, "canal"), i.Canal); } cfg.Set("canais", 1);
            }
            foreach (var a in ins) foreach (var b in ins) { var v = cfg.Array(P(a, "vaza." + b.Key)); if (a != b && v != null) { var z = new Bleed(b.S.Chain); z.Set(v); a.Bleeds[b.Key] = z; } }
        }
        Input Make(string k) { var i = new Input { Key = k }; i.Name = cfg.Get(P(i, "nome"), "Entrada"); i.Kind = cfg.Get(P(i, "tipo"), "microfone"); i.Device = cfg.Get(P(i, "aparelho"), ""); i.Canal = cfg.Get(P(i, "canal"), ""); i.Tint = Col(cfg.Get(P(i, "cor"), Tints[0])); Push(i); return i; }
        float V(Input i, string k, double def) { return (float)cfg.Num(P(i, k), def); }
        void Push(Input i)
        {
            var c = i.S.Chain; c.Noise.Strength = V(i, "forca", 70); c.Noise.Silence = V(i, "silencio", 50); c.Noise.Enabled = cfg.Yes(P(i, "limpar"), true); c.Bass = V(i, "graves", 0); c.Mid = V(i, "medios", 0); c.Treble = V(i, "agudos", 0); c.Comp = V(i, "comp", 0); c.Width = V(i, "abertura", 0); c.Room = V(i, "reverb", 0); c.Volume = V(i, "volume", 0); c.Bypass = cfg.Yes(P(i, "original"), false);
            i.S.Channel = (int)V(i, "lado", 0); i.S.Hear = cfg.Yes(P(i, "ouvir"), i.Kind == "violao");
        }
        void Set(Input i, string k, double v) { cfg.Set(P(i, k), v); Push(i); }
        void AddInput(DeviceInfo d)
        {
            int n = 1; while (cfg.Get("f" + n + ".nome", null) != null) n++; string k = "f" + n, low = d.Name.ToLowerInvariant(), kind = low.StartsWith("viol") || low.Contains("guitar") ? "violao" : low.Contains("usb") || low.Contains("headset") || low.Contains("fone") && !low.StartsWith("microfone") ? "fone" : "microfone", name = kind == "violao" ? "Violão" : kind == "fone" ? "Microfone do fone" : "Microfone", bn = name; int q = 2; while (ins.Any(x => x.Name == name)) name = bn + " " + q++;
            cfg.Set(k + ".nome", name); cfg.Set(k + ".tipo", kind); cfg.Set(k + ".aparelho", d.Id); cfg.Set(k + ".cor", Tints.FirstOrDefault(t => ins.All(x => x.Tint != Col(t))) ?? Tints[n % Tints.Length]); var i = Make(k); ins.Add(i); SaveKeys(); BuildCards(); EnsureTracks(); if (on) StartInput(i); Connect(); cfg.Save();
        }
        void Remove(Input i)
        {
            if (line.Recording) { Note("Pare a gravação antes de remover uma entrada."); return; }
            CloseDrawer(); i.S.Stop(); ins.Remove(i); foreach (var o in ins) { o.Bleeds.Remove(i.Key); cfg.Drop(P(o, "vaza." + i.Key)); } cfg.Drop(i.Key + "."); SaveKeys(); ApplyChans(false); Connect(); if (!line.Clips.Any(c => c.T.Key == i.Key)) line.Tracks.RemoveAll(t => t.Key == i.Key); BuildCards(); EnsureTracks(); cfg.Save();
        }
        void SaveKeys() { cfg.Set("fontes", string.Join(",", ins.Select(x => x.Key).ToArray())); }

        void BuildCards()
        {
            cards.Children.Clear(); foreach (var x in ins)
            {
                var i = x; var b = Xaml<Border>("Cartao.xaml"); Func<string, object> f = b.FindName; i.Card = b; i.Pic = new Picture { Kind = i.Kind, Tint = i.Tint, Width = 118, Height = 118 }; ((Button)f("Pic")).Content = i.Pic; i.TName = (TextBlock)f("Name"); i.TName.Text = i.Name; i.Info = (TextBlock)f("Info"); i.Hear = (ToggleButton)f("Hear"); i.Arm = (ToggleButton)f("Arm"); i.Vol = (Slider)f("Vol");
                i.Hear.Tag = i.Vol.Tag = new SolidColorBrush(i.Tint); i.Arm.SetResourceReference(FrameworkElement.TagProperty, "Rec"); i.Hear.IsChecked = i.S.Hear; i.Arm.IsChecked = cfg.Yes(P(i, "gravar"), true); i.Vol.Value = V(i, "volume", 0);
                foreach (var z in new[] { "Pic", "Gear" }) System.Windows.Automation.AutomationProperties.SetName((Button)f(z), "Configurar " + i.Name); System.Windows.Automation.AutomationProperties.SetName(i.Hear, "Ouvir " + i.Name); System.Windows.Automation.AutomationProperties.SetName(i.Arm, "Gravar " + i.Name); System.Windows.Automation.AutomationProperties.SetName(i.Vol, "Volume de " + i.Name);
                ((StackPanel)f("TunePanel")).Visibility = i.Kind == "violao" ? Visibility.Visible : Visibility.Collapsed; System.Windows.Automation.AutomationProperties.SetName((Button)f("Tune"), "Afinar " + i.Name); ((Button)f("Tune")).Click += delegate { OpenTuner(i); };
                ((Button)f("Pic")).Click += delegate { ShowInput(i); }; ((Button)f("Gear")).Click += delegate { ShowInput(i); }; i.Hear.ToolTip = "Escutar esta entrada no fone, ao vivo"; i.Arm.ToolTip = "Gravar esta entrada numa faixa própria";
                i.Hear.Click += delegate { Set(i, "ouvir", i.Hear.IsChecked == true ? 1 : 0); }; i.Arm.Click += delegate { cfg.Set(P(i, "gravar"), i.Arm.IsChecked == true); }; i.Vol.ToolTip = "Volume. Duplo clique volta ao normal."; i.Vol.ValueChanged += delegate { Set(i, "volume", i.Vol.Value); }; i.Vol.PreviewMouseDoubleClick += delegate(object o, MouseButtonEventArgs e) { i.Vol.Value = 0; e.Handled = true; }; i.Chan = (Button)f("Chan"); i.Chan.Click += delegate { ShowChannel(i, null); }; ChanText(i); cards.Children.Add(b);
            }
            var plus = new Button { Width = 150, Background = Brushes.Transparent, Padding = new Thickness(10) }; var sp = new StackPanel(); var g = new TextBlock { Text = "\uE710", FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) }; g.SetResourceReference(TextBlock.FontFamilyProperty, "Glyph"); g.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); sp.Children.Add(g); sp.Children.Add(new TextBlock { Text = "Adicionar\nmicrofone", TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold }); plus.Content = sp;
            var rect = new System.Windows.Shapes.Rectangle { RadiusX = 14, RadiusY = 14, StrokeThickness = 2, StrokeDashArray = new DoubleCollection(new double[] { 4, 3 }), IsHitTestVisible = false }; rect.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Line"); var wrap = new Grid(); wrap.Children.Add(rect); wrap.Children.Add(plus);
            var list = new StackPanel { MinWidth = 280 }; var pb = new Border { Child = list, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(8) }; pb.SetResourceReference(Border.BackgroundProperty, "Card"); pb.SetResourceReference(Border.BorderBrushProperty, "Line"); var pop = new Popup { Child = pb, PlacementTarget = plus, Placement = PlacementMode.Right, StaysOpen = false, AllowsTransparency = true, HorizontalOffset = 8 }; wrap.Children.Add(pop);
            plus.Click += delegate
            {
                Refresh(); list.Children.Clear(); var t = Txt("Qual microfone?", "L"); t.Margin = new Thickness(12, 6, 12, 6); list.Children.Add(t);
                foreach (var d0 in mics) { var d = d0; var b = new Button { Content = d.Name + (ins.Any(z => z.Device == d.Id) ? "  (já em uso)" : "") }; b.SetResourceReference(FrameworkElement.StyleProperty, "Item"); b.Click += delegate { pop.IsOpen = false; AddInput(d); }; list.Children.Add(b); }
                pop.IsOpen = true;
            }; cards.Children.Add(wrap);
        }

        // ---------- ligar / desligar ----------
        int Buf { get { return (int)cfg.Num("buffer", 128); } } int Policy { get { return (int)cfg.Num("fundo", 0); } }
        public void PowerOn() { on = true; outError = null; foreach (var i in ins) StartInput(i); ApplyOutput(); ApplyChans(true); GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; }
        void PowerOff() { StopRec(); on = false; if (main != null) main.Stop(); main = null; ApplyChans(true); mainMode = ""; foreach (var i in ins) i.S.Stop(); Bleeds(); }
        bool Released { get { return background && Policy == 1 && !line.Playing && !line.Recording; } }
        bool WantFast(Input i) { return cfg.Yes(P(i, "rapida"), i.Kind != "violao") && !(background && Policy != 2); }
        void StartInput(Input i)
        {
            i.Error = null; if (ins.Any(x => x.Canal != "" && x.Canal == i.Device)) { i.Error = "Este microfone é um canal seu: o som daria voltas sem fim."; i.Retry = DateTime.MaxValue; return; }
            var p = cfg.Array("chiado:" + i.Device); if (p != null) i.S.Chain.Noise.SetProfile(p); else i.S.Chain.Noise.ClearProfile();
            try { i.S.Start(i.Device, WantFast(i) && Setup.SharedMs(i.Device) > 5, Buf); if (p == null) { i.S.Chain.Noise.StartLearn(); i.Learning = 1; i.Waiting = false; } }
            catch (Exception e) { i.Error = e.Message; i.Retry = DateTime.Now.AddSeconds(3); }
            Bleeds();
        }
        void Bleeds() { foreach (var i in ins) i.S.Chain.Noise.Bleeds = i.Bleeds.Where(b => (b.Value.State == 1 || cfg.Yes(P(i, "evita." + b.Key), true)) && ins.Any(o => o.Key == b.Key && o.S.Running)).Select(b => b.Value).ToArray(); }
        void Connect() { var l = ins.Select(x => (Sound)x.S).ToList(); foreach (var c in chans) c.Value.Connect(ins.Where(x => x.Canal == c.Key).Select(x => (Sound)x.S)); l.Add(line.Player); if (main != null) main.Connect(l); line.Listen(ins.Select(x => x.S)); Bleeds(); }
        void Gains() { if (main != null) main.Gain = testing ? 0 : (float)Math.Pow(master.Value / 100, 2); }
        DeviceInfo OutDev() { string id = cfg.Get("saida", null); return id == null ? outs.FirstOrDefault(x => x.IsDefault) ?? outs.FirstOrDefault() : outs.FirstOrDefault(x => x.Id == id); }
        void ApplyOutput()
        {
            var d = OutDev(); bool shared = pc.IsChecked == true || (background && Policy != 2); string want = !on || Released ? "" : d == null ? "?" : (shared ? "s" : "x") + Buf + d.Id;
            if (want == mainMode && !(main != null && main.Failed)) return; if (main != null) main.Stop(); main = null; mainMode = want; outError = null; if (want == "") return;
            if (d == null) { outError = "Não achei a saída escolhida. Confira se o fone está ligado."; mainMode = "?"; retryOut = DateTime.Now.AddSeconds(3); return; }
            var o = new Output(d.Id, !shared, false, Buf); try { o.Start(); main = o; Gains(); Connect(); } catch (Exception e) { outError = e.Message; mainMode = "?"; retryOut = DateTime.Now.AddSeconds(3); Connect(); }
        }
        void ApplyFocus() // entrou ou saiu do programa
        {
            if (!on) return; ApplyOutput(); if (line.Recording) return; // a gravacao nunca e interrompida
            foreach (var i in ins) { if (Released && !chans.ContainsKey(i.Canal)) { if (i.S.Running) i.S.Stop(); } else if (!i.S.Running && i.Error == null) StartInput(i); else if (i.S.Running && i.S.WantFast != (WantFast(i) && Setup.SharedMs(i.Device) > 5)) StartInput(i); }
            Bleeds();
        }

        // ---------- gaveta ----------
        void OpenDrawer(string title) { F<TextBlock>("DrawerTitle").Text = title; body.Children.Clear(); drawerTick = null; drawer.Visibility = shade.Visibility = Visibility.Visible; ((ScrollViewer)body.Parent).ScrollToTop(); }
        void CloseDrawer() { drawer.Visibility = shade.Visibility = Visibility.Collapsed; open = null; drawerTick = null; body.Children.Clear(); cfg.Save(); }
        void H(string s) { body.Children.Add(Txt(s, "H")); } TextBlock L(string s) { var t = Txt(s, "L"); body.Children.Add(t); return t; }
        ComboBox Pick(string label, IEnumerable<object> items, int sel, Action<int> f) { if (label != null) L(label); var c = new ComboBox { Margin = new Thickness(0, 0, 0, 12) }; foreach (var x in items) c.Items.Add(x); c.SelectedIndex = sel; if (label != null) System.Windows.Automation.AutomationProperties.SetName(c, label); c.SelectionChanged += delegate { if (c.SelectedIndex >= 0) f(c.SelectedIndex); }; body.Children.Add(c); return c; }
        CheckBox Switch(string label, bool v, Action<bool> f) { var c = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsChecked = v, Margin = new Thickness(0, 4, 0, 8) }; c.Click += delegate { f(c.IsChecked == true); }; body.Children.Add(c); return c; }
        Slider Slide(string name, double lo, double hi, double v, double def, string unit, Color tint, Action<double> f)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) }; foreach (var w in new[] { 128.0, 0, 56 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            var s = new Slider { Minimum = lo, Maximum = hi, Value = v, SmallChange = 1, LargeChange = (hi - lo) / 10, IsSnapToTickEnabled = true, TickFrequency = 1, ToolTip = "Duplo clique volta ao padrão", Tag = new SolidColorBrush(tint) }; System.Windows.Automation.AutomationProperties.SetName(s, name); var t = new TextBlock { TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }; t.SetResourceReference(TextBlock.ForegroundProperty, "Soft"); Action show = delegate { t.Text = (lo < 0 && s.Value > 0 ? "+" : "") + s.Value.ToString("0") + unit; }; show();
            s.ValueChanged += delegate { show(); f(s.Value); }; s.PreviewMouseDoubleClick += delegate(object o, MouseButtonEventArgs e) { s.Value = def; e.Handled = true; }; Grid.SetColumn(s, 1); Grid.SetColumn(t, 2); g.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }); g.Children.Add(s); g.Children.Add(t); body.Children.Add(g); return s;
        }
        // ---------- canais (microfones virtuais) ----------
        readonly List<Cable> fakes = new List<Cable>(); // so nos testes
        Cable Chan(string mic) { return mic == "" ? null : cables.FirstOrDefault(c => c.Mic == mic); }
        Cable FreeCable() { return cables.FirstOrDefault(c => (c.Fresh || cfg.Yes("meucanal:" + c.Mic, false)) && ins.All(x => x.Canal != c.Mic && x.Device != c.Mic)); } // nunca pega sozinho um cabo que outra pessoa ou programa nomeou
        string Pending(Input i) { return cfg.Get(P(i, "canalnovo"), ""); }
        string Users(Cable c, Input but) { return string.Join(", ", ins.Where(x => x != but && x.Canal == c.Mic).Select(x => x.Name).ToArray()); }
        void ChanText(Input i) { if (i.Chan == null) return; var c = Chan(i.Canal); string t = c != null ? "Canal: " + c.Name : i.Canal != "" ? "Canal não encontrado" : Pending(i) != "" ? "Canal esperando o cabo" : "+  Criar canal"; if (t.Equals(i.Chan.Tag)) return; i.Chan.Tag = t; i.Chan.Content = new TextBlock { Text = t, TextTrimming = TextTrimming.CharacterEllipsis }; i.Chan.ToolTip = c != null ? "Nos outros programas, escolha o microfone \"" + c.Full + "\"" : "Mandar esta entrada para outros programas como um microfone"; System.Windows.Automation.AutomationProperties.SetName(i.Chan, i.Name + ". " + t); }
        void ApplyChans(bool all)
        {
            foreach (var k in chans.Keys.ToArray()) if (all || !on || chans[k].Failed || Chan(k) == null || ins.All(i => i.Canal != k)) { chans[k].Stop(); chans.Remove(k); }
            var d = OutDev(); if (on) foreach (var k in ins.Select(i => i.Canal).Distinct()) { var c = Chan(k); if (c == null || chans.ContainsKey(k) || (d != null && d.Id == c.Out && !testing)) continue; var o = new Output(c.Out, false, true, 480); /* 10 ms: com menos, o VAC deixa pequenos vazios */ if (testing) o.Gain = 0; try { o.Start(); chans[k] = o; } catch (Exception e) { Note("Canal " + c.Name + ": " + e.Message); } }
            Connect(); foreach (var i in ins) ChanText(i);
        }
        void WatchCables() // de tempos em tempos: cabo novo instalado, cabo que voltou, canal esperando
        {
            retryChan = DateTime.Now.AddSeconds(3); if (ins.All(i => i.Canal == "" && Pending(i) == "") || ins.All(i => Pending(i) == "" && (i.Canal == "" || chans.ContainsKey(i.Canal) || !on))) return; Refresh();
            foreach (var i in ins) if (Pending(i) != "" && FreeCable() != null) { string m = Create(i, Pending(i)); if (m != null) { cfg.Set(P(i, "canalnovo"), ""); Note(m); } else Note("Canal \"" + Chan(i.Canal).Name + "\" pronto."); }
            ApplyChans(false);
        }
        void Send(Input i, string mic) { i.Canal = mic; cfg.Set(P(i, "canal"), mic); cfg.Set(P(i, "canalnovo"), ""); cfg.Save(); ApplyChans(false); }
        string NameChan(Cable c, string name) // devolve o motivo se nao der
        {
            if (name == "") return "Escreva um nome para o canal."; if (cables.Any(x => x != c && x.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) return "Já existe um canal com esse nome.";
            if (testing) { c.Name = name; c.Full = name + " (VB-Audio)"; c.Fresh = false; } else if (c.Name != name) try { Devices.Rename(c.Mic, name); Refresh(); } catch (Exception e) { return e.Message; }
            cfg.Set("meucanal:" + c.Mic, 1); cfg.Save(); foreach (var i in ins) ChanText(i); return null;
        }
        string Create(Input i, string name)
        {
            if (name == "") return "Escreva um nome para o canal."; var c = FreeCable(); if (c == null) { if (cables.Any(x => x.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) return "Já existe um canal com esse nome."; cfg.Set(P(i, "canalnovo"), name); cfg.Save(); ChanText(i); return null; }
            string m = NameChan(c, name); if (m == null) Send(i, c.Mic); return m;
        }
        void ShowChannel(Input i, string say)
        {
            Refresh(); OpenDrawer("Canal: " + i.Name); open = null; var c = Chan(i.Canal); string wait = Pending(i), was = i.Canal + "|" + wait + "|" + cables.Count; var err = Txt(say ?? "", "L"); err.SetResourceReference(TextBlock.ForegroundProperty, "Rec");
            Func<string, string, Action<string>, TextBox> name = delegate(string v, string label, Action<string> go)
            {
                L("Nome que aparece nos outros programas"); var t = new TextBox { Text = v, MaxLength = 40, Margin = new Thickness(0, 0, 0, 10) }; System.Windows.Automation.AutomationProperties.SetName(t, "Nome do canal"); body.Children.Add(t); var b = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) }; b.SetResourceReference(FrameworkElement.StyleProperty, "Main"); body.Children.Add(b); body.Children.Add(err);
                b.Click += delegate { go(t.Text.Trim()); }; t.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; go(t.Text.Trim()); } }; return t;
            };
            Action<string> make = delegate(string n) { string m = Create(i, n); if (m != null) err.Text = m; else ShowChannel(i, null); };
            if (c != null)
            {
                name(c.Name, "Salvar nome", delegate(string n) { string m = NameChan(c, n); if (m != null) err.Text = m; else ShowChannel(i, null); }); L("Nos outros programas, escolha o microfone \"" + c.Full + "\". O Windows acrescenta a parte entre parênteses."); var d = OutDev(); if (d != null && d.Id == c.Out && !testing) L("Este canal está escolhido como a saída onde você escuta. Troque a saída em Preferências para ele funcionar.");
                string with = Users(c, i); if (with != "") { L("No mesmo canal, misturado: " + with + "."); var own = new Button { Content = "Criar um canal só para esta entrada", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 8) }; own.Click += delegate { string n = i.Name; int q = 2; while (cables.Any(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase))) n = i.Name + " " + q++; make(n); }; if (wait == "") body.Children.Add(own); }
            }
            else if (i.Canal != "") L("O cabo deste canal não está mais no Windows. Escolha outro abaixo ou crie um novo.");
            if (wait != "")
            {
                H("Falta um cabo para \"" + wait + "\""); L("Cada canal separado usa um cabo virtual do Windows, e todos os seus já têm dono. Instale mais um, uma vez só:"); L("Virtual Audio Cable Lite: um cabo a mais, grátis para uso pessoal em casa.\nVB-Audio A+B ou C+D: dois cabos cada, com doação no valor que você definir.\n\nBaixe, extraia e abra o instalador como administrador. Se ele pedir, reinicie o PC. Depois o canal fica pronto sozinho, já com esse nome.");
                var vac = new Button { Content = "Abrir o site do VAC Lite", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 2) }; vac.SetResourceReference(FrameworkElement.StyleProperty, "Main"); vac.Click += delegate { Process.Start("https://vac.muzychenko.net/en/download.htm"); }; body.Children.Add(vac);
                var site = new Button { Content = "Abrir o site da VB-Audio", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 8) }; site.Click += delegate { Process.Start("https://vb-audio.com/Cable/"); }; body.Children.Add(site); var no = new Button { Content = "Desistir deste canal", HorizontalAlignment = HorizontalAlignment.Left }; no.Click += delegate { cfg.Set(P(i, "canalnovo"), ""); cfg.Save(); ChanText(i); ShowChannel(i, null); }; body.Children.Add(no);
            }
            else if (c == null) { L("O som limpo desta entrada vira um microfone para o Discord, OBS, WhatsApp e outros. Funciona mesmo com o Me ouvir desligado."); name(i.Name, "Criar canal", make); }
            var rest = cables.Where(x => x != c && ins.All(z => z.Device != x.Mic)).ToList(); if (rest.Count > 0) { H(c == null ? "Ou use um canal que já existe" : "Trocar de canal"); foreach (var r0 in rest) { var r = r0; string u = Users(r, i); var b = new Button { Content = r.Name + (u != "" ? "  (com " + u + ")" : "") }; b.SetResourceReference(FrameworkElement.StyleProperty, "Item"); b.Click += delegate { Send(i, r.Mic); ShowChannel(i, null); }; body.Children.Add(b); } }
            if (i.Canal != "") { var stop = new Button { Content = "Parar de enviar", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0) }; stop.SetResourceReference(Control.ForegroundProperty, "Rec"); stop.Click += delegate { Send(i, ""); ShowChannel(i, null); }; body.Children.Add(stop); }
            drawerTick = delegate { if (was != i.Canal + "|" + Pending(i) + "|" + cables.Count) ShowChannel(i, null); };
        }
        // ---------- afinador ----------
        TunerBox tuner; Input tuning; double testTone;
        void OpenTuner(Input i)
        {
            if (tuner != null) return; CloseDrawer(); if (!on) PowerOn(); tuning = i; tuner = new TunerBox((int)cfg.Num("afinacao", 0), delegate(int n) { cfg.Set("afinacao", n); cfg.Save(); }, CloseTuner);
            tuner.Read = delegate(float[] b) { if (testTone > 0) { for (int k = 0; k < b.Length; k++) { double p = 2 * Math.PI * testTone * k / 48000; b[k] = (float)(0.05 * Math.Sin(p) + 0.04 * Math.Sin(2 * p) + 0.02 * Math.Sin(3 * p)); } return true; } if (!tuning.S.Running) return false; tuning.S.Chain.CopyPlain(b); return true; };
            tuner.Trouble = delegate { return tuning.Error != null ? tuning.Error : !tuning.S.Running ? "Esta entrada está desligada." : null; }; F<Grid>("Root").Children.Add(tuner.View); tuner.Close.Focus();
        }
        void CloseTuner() { if (tuner == null) return; F<Grid>("Root").Children.Remove(tuner.View); tuner = null; tuning = null; }
        static int Idx(IList<DeviceInfo> l, string id) { for (int i = 0; i < l.Count; i++) if (l[i].Id == id) return i; return -1; }

        void ShowInput(Input i)
        {
            Refresh(); OpenDrawer(i.Name); open = i; var devs = mics.ToList();
            Pick("Microfone que capta o som", devs.Cast<object>(), Idx(devs, i.Device), delegate(int n) { if (line.Recording) return; i.Device = devs[n].Id; cfg.Set(P(i, "aparelho"), i.Device); foreach (var o in ins) { o.Bleeds.Remove(i.Key); cfg.Drop(P(o, "vaza." + i.Key)); } i.Bleeds.Clear(); cfg.Drop(P(i, "vaza.")); if (on) StartInput(i); ShowInput(i); }).IsEnabled = !line.Recording;
            Pick("Lado do cabo", new object[] { "Achar sozinho (recomendado)", "Só o esquerdo", "Só o direito", "Os dois somados" }, (int)V(i, "lado", 0), delegate(int n) { Set(i, "lado", n); });

            H("Canal para outros programas"); var ch = new Button { Content = i.Canal == "" ? "Criar canal" : "Mudar canal ou nome", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) }; ch.Click += delegate { ShowChannel(i, null); }; body.Children.Add(ch);
            H("Chiado"); Switch("Tirar o chiado", cfg.Yes(P(i, "limpar"), true), delegate(bool b) { Set(i, "limpar", b ? 1 : 0); }); var msg = L(""); var bar = new ProgressBar { Maximum = 1, Margin = new Thickness(0, 2, 0, 8) }; body.Children.Add(bar);
            var learn = new Button { Content = "Aprender o chiado", Margin = new Thickness(0, 2, 0, 10), HorizontalAlignment = HorizontalAlignment.Left }; body.Children.Add(learn); learn.Click += delegate { i.Waiting = false; i.Learning = 1; i.S.Chain.Noise.StartLearn(); };
            Slide("Força", 0, 100, V(i, "forca", 70), 70, "%", i.Tint, delegate(double v) { Set(i, "forca", v); }); Slide("Corte no silêncio", 0, 100, V(i, "silencio", 50), 50, "%", i.Tint, delegate(double v) { Set(i, "silencio", v); });

            H("Não captar o som de"); var others = ins.Where(x => x != i).ToList(); TextBlock bm = null; ProgressBar bb = null;
            if (others.Count == 0) L("Adicione outra entrada para usar este filtro. Ele serve, por exemplo, para o microfone não gravar o violão.");
            else
            {
                L("Para o filtro aprender, toque ou fale só na outra entrada por 5 segundos, sem usar esta.");
                foreach (var o0 in others)
                {
                    var o = o0; var g = new DockPanel { Margin = new Thickness(0, 4, 0, 6) }; var re = new Button { Content = "Aprender de novo", FontSize = 13, Padding = new Thickness(10, 5, 10, 5) }; DockPanel.SetDock(re, Dock.Right); g.Children.Add(re);
                    var cb = new CheckBox { Content = o.Name, IsChecked = i.Bleeds.ContainsKey(o.Key) && cfg.Yes(P(i, "evita." + o.Key), true), VerticalAlignment = VerticalAlignment.Center }; g.Children.Add(cb); body.Children.Add(g); re.Visibility = i.Bleeds.ContainsKey(o.Key) ? Visibility.Visible : Visibility.Collapsed;
                    Action start = delegate { Bleed b; if (!i.Bleeds.TryGetValue(o.Key, out b)) i.Bleeds[o.Key] = b = new Bleed(o.S.Chain); b.Learn(); i.BleedMsg = null; re.Visibility = Visibility.Visible; Bleeds(); };
                    cb.Click += delegate { bool y = cb.IsChecked == true; cfg.Set(P(i, "evita." + o.Key), y); Bleed b; if (y && (!i.Bleeds.TryGetValue(o.Key, out b) || !b.Ready)) start(); else { if (!y && i.Bleeds.TryGetValue(o.Key, out b) && b.State == 1) b.State = 0; Bleeds(); } }; re.Click += delegate { cb.IsChecked = true; cfg.Set(P(i, "evita." + o.Key), true); start(); };
                }
                bm = L(""); bb = new ProgressBar { Maximum = 1, Margin = new Thickness(0, 2, 0, 0) }; body.Children.Add(bb);
            }

            H("Timbre"); var pr = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; body.Children.Add(pr); var keys = new[] { "graves", "medios", "agudos", "comp", "abertura", "reverb" }; var names = new[] { "Graves", "Médios", "Agudos", "Compressor", "Abertura estéreo", "Reverb" }; var sl = new Slider[6];
            for (int n = 0; n < 6; n++) { int m = n; sl[n] = Slide(names[n], n < 3 ? -12 : 0, n < 3 ? 12 : 100, V(i, keys[n], 0), 0, n < 3 ? " dB" : "%", i.Tint, delegate(double v) { Set(i, keys[m], v); }); }
            var ps = i.Kind == "violao" || i.Kind == "teclado" ? new[] { "Natural:0,0,0,0,0,0", "Dedilhado:1,-2,3,35,35,18", "Batida:-2,-3,4,50,25,8", "Palco:2,-2,2,30,60,40" } : new[] { "Natural:0,0,0,0,0,0", "Voz clara:-3,-1,4,35,0,0", "Rádio:3,-2,3,65,0,0", "Cantar:-1,-1,3,45,15,28" };
            foreach (var p0 in ps) { var p = p0.Split(':'); var b = new Button { Content = p[0], Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(11, 6, 11, 6), FontSize = 13 }; b.Click += delegate { var v = p[1].Split(','); for (int n = 0; n < 6; n++) sl[n].Value = double.Parse(v[n], CultureInfo.InvariantCulture); }; pr.Children.Add(b); }
            Switch("Ouvir sem nenhum filtro (para comparar)", cfg.Yes(P(i, "original"), false), delegate(bool b) { Set(i, "original", b ? 1 : 0); });

            H("Mais opções"); L("Nome"); var tb = new TextBox { Text = i.Name, MaxLength = 28, Margin = new Thickness(0, 0, 0, 12) }; body.Children.Add(tb); tb.TextChanged += delegate { var s = tb.Text.Trim(); if (s == "") return; i.Name = s; i.TName.Text = s; cfg.Set(P(i, "nome"), s); F<TextBlock>("DrawerTitle").Text = s; var t = line.Tracks.FirstOrDefault(z => z.Key == i.Key); if (t != null) { t.Name = s; seen = -1; } };
            Pick("Ícone", Picture.KindNames, Array.IndexOf(Picture.Kinds, i.Kind), delegate(int n) { i.Kind = Picture.Kinds[n]; cfg.Set(P(i, "tipo"), i.Kind); BuildCards(); });
            Switch("Captura rápida (menos atraso; enquanto isso, outros programas não usam este microfone)", cfg.Yes(P(i, "rapida"), i.Kind != "violao"), delegate(bool b) { cfg.Set(P(i, "rapida"), b); if (on && !line.Recording) StartInput(i); });
            var del = new Button { Content = "Remover esta entrada", Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; del.SetResourceReference(Control.ForegroundProperty, "Rec"); del.Click += delegate { Remove(i); }; body.Children.Add(del);

            drawerTick = delegate
            {
                var z = i.S.Chain.Noise; bar.Visibility = z.LearnState == 1 ? Visibility.Visible : Visibility.Collapsed; bar.Value = z.LearnProgress; learn.IsEnabled = i.S.Running;
                msg.Text = z.LearnState == 1 ? (i.Waiting ? "Ouvi som durante a medição. Fique em silêncio uns 4 segundos que eu aprendo sozinho." : "Ouvindo o chiado... fique em silêncio.") : z.HasProfile ? "Chiado aprendido. Refaça se ele voltar ou se você mudar o volume da entrada no Windows." : "Ainda não aprendi o chiado desta entrada.";
                if (bm != null) { var b = i.Bleeds.Values.FirstOrDefault(q => q.State == 1); bb.Visibility = b != null ? Visibility.Visible : Visibility.Collapsed; if (b != null) { bb.Value = b.Progress; var on2 = ins.FirstOrDefault(q => q.S.Chain == b.From); bm.Text = "Agora toque só: " + (on2 == null ? "a outra entrada" : on2.Name) + ". Não use esta entrada."; } else bm.Text = i.BleedMsg ?? ""; }
            }; drawerTick();
        }

        void ShowPrefs()
        {
            Refresh(); OpenDrawer("Preferências"); open = null; var o = outs.ToList(); var cur = OutDev();
            Pick("Onde você escuta", o.Cast<object>(), cur == null ? -1 : Idx(o, cur.Id), delegate(int n) { cfg.Set("saida", o[n].Id); mainMode = "?"; ApplyOutput(); ApplyChans(false); });
            Pick("Buffer", new object[] { "128 amostras (mais rápido)", "256 amostras (se o som estalar)", "480 amostras (mais seguro)" }, Math.Max(0, Array.IndexOf(Bufs, Buf)), delegate(int n) { cfg.Set("buffer", Bufs[n]); if (line.Recording) return; if (on) { foreach (var i in ins) StartInput(i); mainMode = "?"; ApplyOutput(); ApplyChans(true); } }).IsEnabled = !line.Recording;
            H("Liberar a placa de som"); L("Com o atraso mínimo, o Windows não deixa outro programa tocar no mesmo fone. Quando eu for para outro programa:"); var ex = new[] { "O PC volta a tocar e você continua se ouvindo, com um pouco mais de atraso.", "O programa solta o fone e os microfones. Se estiver gravando ou tocando, ele só divide o fone.", "O violão mantém o atraso mínimo sempre, e o resto do PC fica mudo neste fone." }; TextBlock e2 = null;
            Pick(null, new object[] { "Dividir a placa (recomendado)", "Soltar a placa por completo", "Não liberar" }, Policy, delegate(int n) { cfg.Set("fundo", n); e2.Text = ex[n]; }); e2 = L(ex[Policy]);
            Switch("Ouvir o PC junto o tempo todo", pc.IsChecked == true, delegate(bool b) { pc.IsChecked = b; cfg.Set("modo", b ? 1 : 0); ApplyOutput(); });
            H("Canais para outros programas"); foreach (var c in cables) { string u = Users(c, null); L("\"" + c.Name + "\": " + (u == "" ? "livre ou usado por outro programa" : u)); } L("Crie e renomeie pelo botão de canal no cartão de cada entrada.");
            H("Aparência"); Pick(null, new object[] { "Claro", "Escuro" }, cfg.Get("tema", "claro") == "escuro" ? 1 : 0, delegate(int n) { cfg.Set("tema", n == 1 ? "escuro" : "claro"); Theme(); view.InvalidateVisual(); foreach (var i in ins) i.Pic.InvalidateVisual(); });
            H("Gravações"); var f = new Button { Content = "Abrir a pasta das gravações", HorizontalAlignment = HorizontalAlignment.Left }; f.Click += delegate { Directory.CreateDirectory(root); Process.Start("explorer.exe", "\"" + (line.Folder != null && Directory.Exists(line.Folder) ? line.Folder : root) + "\""); }; body.Children.Add(f);
        }

        // ---------- timeline ----------
        void EnsureTracks() { foreach (var i in ins) if (line.Tracks.All(t => t.Key != i.Key)) line.Tracks.Add(new Track { Key = i.Key, Name = i.Name, Icon = i.Kind, Color = i.Tint.ToString() }); line.Version++; }
        void ListSessions()
        {
            bool was = loading; loading = true; session.Items.Clear(); session.Items.Add("+ Nova gravação"); if (Directory.Exists(root)) foreach (var d in new DirectoryInfo(root).GetDirectories().Where(x => File.Exists(Path.Combine(x.FullName, "projeto.txt")) || x.FullName == line.Folder).OrderByDescending(x => x.CreationTime)) session.Items.Add(d.Name);
            session.SelectedItem = line.Folder == null ? null : Path.GetFileName(line.Folder); if (session.SelectedIndex < 0) session.SelectedIndex = 0; loading = was;
        }
        void OpenSession(string f) { try { int lost = line.Load(f); if (lost > 0) Note(lost + " trecho(s) não abriram porque o arquivo sumiu da pasta."); cfg.Set("sessao", Path.GetFileName(f)); } catch (Exception e) { Note("Não consegui abrir: " + e.Message); line.Clear(); } EnsureTracks(); }
        void NeedFolder() { if (line.Folder != null) return; string b = Path.Combine(root, "Gravação " + DateTime.Now.ToString("yyyy-MM-dd HH'h'mm")), p = b; for (int n = 2; Directory.Exists(p); n++) p = b + " (" + n + ")"; Directory.CreateDirectory(p); line.Folder = p; line.Save(); cfg.Set("sessao", Path.GetFileName(p)); ListSessions(); }
        void ToggleRec()
        {
            if (line.Recording) { StopRec(); return; } if (!on) PowerOn(); EnsureTracks(); var l = ins.Where(i => i.Arm.IsChecked == true && i.S.Running).Select(i => new KeyValuePair<Source, Track>(i.S, line.Tracks.First(t => t.Key == i.Key))).ToList();
            if (l.Count == 0) { Note("Marque o botão Gravar embaixo de pelo menos uma entrada que esteja funcionando."); return; } try { NeedFolder(); line.Record(l); } catch (Exception e) { Note("Não consegui gravar: " + e.Message); }
        }
        void StopRec() { if (!line.Recording) return; var f = main == null ? null : main.Find(line.Player); string err = line.StopAll(f == null ? 0 : f.DelayMs + main.BufferMs); ListSessions(); Note(err == null ? "Gravação salva." : "A gravação teve um problema: " + err); if (background) ApplyFocus(); }
        void TogglePlay() { if (line.Recording) StopRec(); else if (line.Playing) line.StopAll(0); else { if (!on) PowerOn(); line.Play(); if (!line.Playing) Note("Ainda não há nada gravado para tocar."); } }
        void Split() { if (line.Recording) return; long p = line.Pos; var c = view.Selected != null && line.Clips.Contains(view.Selected) ? view.Selected : line.Clips.FirstOrDefault(x => p > x.Start && p < x.End); if (c == null || p <= c.Start + 480 || p >= c.End - 480) { Note("Coloque o cursor no meio de um trecho para cortar."); return; } var b = new Clip(c.T, c.W, p, c.Offset + p - c.Start, c.End - p); line.Replace(c, new Clip(c.T, c.W, c.Start, c.Offset, p - c.Start), b); view.Selected = b; }
        void Delete() { if (line.Recording || view.Selected == null || !line.Clips.Contains(view.Selected)) return; line.Replace(view.Selected); view.Selected = null; Note("Trecho excluído. Ctrl+Z desfaz."); }
        void Import()
        {
            if (line.Recording) return; var d = new Microsoft.Win32.OpenFileDialog { Filter = "Áudio WAV|*.wav", InitialDirectory = Directory.Exists(root) ? root : null }; if (d.ShowDialog(W) != true) return;
            try { NeedFolder(); string f = line.Import(d.FileName), n = Path.GetFileNameWithoutExtension(d.FileName); var t = new Track { Key = "i" + DateTime.Now.Ticks, Name = n, Icon = "outro", Color = Tints[line.Tracks.Count % Tints.Length] }; line.Tracks.Add(t); var m = line.Map(f); line.Edit(line.Clips.Concat(new[] { new Clip(t, m, 0, 0, m.Frames) }).ToArray()); } catch (Exception e) { Note("Não consegui importar: " + e.Message); }
        }
        void Export()
        {
            if (line.Recording) return; if (line.Clips.Length == 0) { Note("Ainda não há nada gravado para exportar."); return; } var d = new Microsoft.Win32.SaveFileDialog { Filter = "Áudio WAV|*.wav", FileName = Path.GetFileName(line.Folder) + ".wav", InitialDirectory = line.Folder }; if (d.ShowDialog(W) != true) return;
            string p = d.FileName; if (line.Clips.Any(c => string.Equals(c.W.Path, p, StringComparison.OrdinalIgnoreCase))) { Note("Escolha outro nome: esse arquivo é uma das faixas."); return; } Note("Exportando...");
            ThreadPool.QueueUserWorkItem(delegate { string m; try { string t = p + ".tmp"; File.Delete(t); line.Export(t); File.Delete(p); File.Move(t, p); m = "Exportado: " + Path.GetFileName(p); } catch (Exception e) { m = "Não consegui exportar: " + e.Message; } W.Dispatcher.BeginInvoke(new Action(delegate { Note(m); })); });
        }
        void Zoomed() { double old = view.PxPerSec, x = (line.Pos / 48000.0 - view.Left) * old; view.PxPerSec = 4 * Math.Pow(100, zoom.Value / 100); if (x >= 0 && x <= view.ActualWidth) view.Left = Math.Max(0, line.Pos / 48000.0 - x / view.PxPerSec); cfg.Set("zoom", zoom.Value); view.InvalidateVisual(); Bar(); }
        void Bar() { double vis = Math.Max(1, view.ActualWidth) / view.PxPerSec, end = Math.Max(line.End, line.Pos) / 48000.0 + vis * 0.5; scroll.ViewportSize = vis; scroll.LargeChange = vis; scroll.Maximum = Math.Max(0, Math.Max(end, view.Left + vis) - vis); scroll.Value = view.Left; }
        void BuildHeads()
        {
            heads.Children.Clear(); foreach (var t0 in line.Tracks)
            {
                var t = t0; var g = new Grid { Height = TimelineView.Lane, Margin = new Thickness(16, 0, 10, 0) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.Children.Add(new Picture { Kind = t.Icon, Tint = Col(t.Color), Ring = false, Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Left });
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(sp, 1); g.Children.Add(sp); sp.Children.Add(new TextBlock { Text = t.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = t.Name, Margin = new Thickness(0, 0, 0, 4) }); var r = new DockPanel(); sp.Children.Add(r);
                var m = new ToggleButton { Content = "M", IsChecked = t.Mute, ToolTip = "Deixar esta faixa muda" }; var s = new ToggleButton { Content = "S", IsChecked = t.Solo, ToolTip = "Ouvir só esta faixa", Margin = new Thickness(4, 0, 6, 0) }; foreach (var b in new[] { m, s }) { b.SetResourceReference(FrameworkElement.StyleProperty, "Mini"); b.SetResourceReference(FrameworkElement.TagProperty, "Accent"); r.Children.Add(b); }
                m.Click += delegate { t.Mute = m.IsChecked == true; line.Save(); view.InvalidateVisual(); }; s.Click += delegate { t.Solo = s.IsChecked == true; line.Save(); }; var v = new Slider { Minimum = 0, Maximum = 150, Value = t.Gain * 100, ToolTip = "Volume da faixa", Tag = new SolidColorBrush(Col(t.Color)) }; v.ValueChanged += delegate { t.Gain = (float)(v.Value / 100); }; v.LostMouseCapture += delegate { line.Save(); }; r.Children.Add(v); heads.Children.Add(g);
            }
        }
        void Keys(object o, KeyEventArgs e)
        {
            if (tuner != null) { if (e.Key == Key.Escape) { CloseTuner(); e.Handled = true; } return; }
            if (e.Key == Key.Escape && drawer.Visibility == Visibility.Visible) { CloseDrawer(); e.Handled = true; return; } if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox || Keyboard.FocusedElement is ComboBoxItem || drawer.Visibility == Visibility.Visible) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0; e.Handled = true; if (e.IsRepeat) return;
            if (e.Key == Key.Space) TogglePlay(); else if (ctrl && e.Key == Key.Z) line.Undo(); else if (ctrl) e.Handled = false; else if (e.Key == Key.R) ToggleRec(); else if (e.Key == Key.S) Split(); else if (e.Key == Key.Delete) Delete(); else if (e.Key == Key.Home) { line.Pos = 0; view.Left = 0; view.InvalidateVisual(); } else e.Handled = false;
        }

        // ---------- atualizacao da tela ----------
        static double Db(double v) { return Math.Max(-60, 20 * Math.Log10(v + 1e-9)); }
        void Tick()
        {
            ticks++; if (on && main != null && main.Failed) { outError = main.Error.Message; main.Stop(); main = null; mainMode = "?"; retryOut = DateTime.Now.AddSeconds(2); }
            if (on && mainMode == "?" && DateTime.Now > retryOut) { Refresh(); ApplyOutput(); } if (chans.Values.Any(c => c.Failed)) { ApplyChans(false); retryChan = DateTime.Now.AddSeconds(3); } if (DateTime.Now > retryChan) WatchCables();
            foreach (var i in ins)
            {
                var s = i.S; var c = s.Chain; if (s.Failed) { i.Error = s.Error == null ? "Parou de responder." : s.Error.Message; s.Stop(); i.Retry = DateTime.Now.AddSeconds(2); Bleeds(); } if (on && i.Error != null && DateTime.Now > i.Retry && !Released) StartInput(i);
                double p = Db(c.PeakIn); c.PeakIn = c.PeakOut = 0; i.Level = s.Running ? Math.Max(p, i.Level - 1.6) : -60; if (s.Running && p > -0.3) i.Clip = 90; else if (i.Clip > 0) i.Clip--; i.Pic.Set(i.Level, i.Clip > 0);
                int ls = c.Noise.LearnState; if (i.Learning == 1 && ls == 2) { i.Learning = 0; i.Waiting = false; cfg.Set("chiado:" + i.Device, c.Noise.GetProfile()); cfg.Save(); } else if (i.Learning == 1 && ls == 3) { i.Waiting = true; c.Noise.StartLearn(); }
                foreach (var b in i.Bleeds.ToArray()) if (b.Value.State == 2) { b.Value.State = 0; cfg.Set(P(i, "vaza." + b.Key), b.Value.Get()); cfg.Save(); i.BleedMsg = "Pronto, filtro aprendido."; } else if (b.Value.State == 3) { b.Value.State = 0; i.BleedMsg = "Não ouvi a outra entrada. Toque mais forte e clique em Aprender de novo."; if (!b.Value.Ready) { i.Bleeds.Remove(b.Key); if (open == i) { string m = i.BleedMsg; ShowInput(i); i.BleedMsg = m; } } Bleeds(); }
                if (ticks % 8 == 0) { string t = !on ? "Desligado" : i.Error != null ? i.Error : !s.Running ? "Solto para outros programas" : i.Clip > 0 ? "Estourando! Abaixe o volume deste microfone no Windows." : ls == 1 ? (i.Waiting ? "Silêncio por 4 segundos para eu aprender o chiado" : "Aprendendo o chiado...") : !s.Hear ? "Clique no fone para se ouvir" : main == null ? "" : "Ao vivo, " + Delay(s).ToString("0") + " ms de atraso"; if (i.Info.Text != t) { i.Info.Text = t; i.Info.ToolTip = t; } }
            }
            if (tuner != null) tuner.Tick(); if (drawerTick != null && ticks % 4 == 0) drawerTick();
            bool r = line.Recording, pl = line.Playing; if (line.Version != seen) { seen = line.Version; foreach (var t in line.Tracks) { var i = ins.FirstOrDefault(x => x.Key == t.Key); if (i != null) { t.Icon = i.Kind; } } BuildHeads(); view.InvalidateMeasure(); view.InvalidateVisual(); Bar(); } else if (r && ticks % 3 == 0) view.InvalidateVisual();
            long pos = line.Pos; if (pl || r) { double x = (pos / 48000.0 - view.Left) * view.PxPerSec; if (x > view.ActualWidth * 0.92 || x < 0) { view.Left = Math.Max(0, pos / 48000.0 - view.ActualWidth * 0.1 / view.PxPerSec); view.InvalidateVisual(); Bar(); } } head.Refresh();
            double sec = pos / 48000.0; time.Text = (int)(sec / 60) + ":" + ((int)sec % 60).ToString("00") + "," + (int)(sec * 10 % 10); rec.Content = r ? "■  Parar" : "●  Gravar"; play.Content = pl || r ? "\uE71A" : "\uE768"; F<Button>("Undo").IsEnabled = line.CanUndo && !r; F<Button>("Del").IsEnabled = view.Selected != null && !r;
            if (ticks % 8 == 0 && DateTime.Now > note) Say(!on ? "Desligado. Clique no botão de ligar." : outError != null ? outError : main == null ? "Placa de som solta para os outros programas." : r ? "Gravando." : (main.Exclusive ? "Ligado com atraso mínimo. Só este programa toca no fone agora." : "Ligado, dividindo o fone com o resto do PC."));
        }
        double Delay(Sound s) { var f = main == null ? null : main.Find(s); return f == null ? 0 : f.DelayMs + main.BufferMs; }

        // ---------- testes ----------
        public void Shot(string path) { W.UpdateLayout(); var r = F<Grid>("Root"); var b = new RenderTargetBitmap((int)(r.ActualWidth * 1.25), (int)(r.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32); b.Render(r); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(path)) e.Save(f); }
        public string Report() { return status.Text + " | " + string.Join(" | ", ins.Select(i => i.Name + ": " + i.Info.Text + " rapida=" + i.S.Fast + " periodo=" + i.S.Period + " carga=" + (i.S.Load * 100).ToString("0") + "% falhas=" + i.S.Glitch).ToArray()) + (main == null ? "" : " | saida " + (main.Exclusive ? "exclusiva" : "dividida") + " " + main.Period + " atrasos=" + main.Late + " vazios=" + string.Join("/", main.Feeds.Select(f => f.Empty.ToString()).ToArray())) + " | clips=" + line.Clips.Length + " travadas=" + line.Stalls + " | canais " + Chans(); }
        public void TestCable(string id) { fakes.Add(new Cable { Mic = id, Out = outs.First(x => x.Name.StartsWith("Sa") && x.Name.Contains("Digital")).Id, Name = id + " Output", Full = id + " Output (VB-Audio)", Fresh = true }); Refresh(); } public string TestCreate(int n, string name) { string m = Create(ins[n], name); ShowChannel(ins[n], m); return m ?? "ok"; } public void TestSend(int n, string mic) { Send(ins[n], mic); } public void TestChan(int n) { ShowChannel(ins[n], null); } public string TestName(int n, string name) { return NameChan(Chan(ins[n].Canal), name) ?? "ok"; }
        public string Chans() { return string.Join(" | ", ins.Select(i => i.Name + " [" + i.Chan.Tag + "]").ToArray()) + " => " + string.Join(" ; ", chans.Select(c => c.Key + ": " + string.Join("+", c.Value.Feeds.Select(f => ins.First(i => i.S == f.S).Name).ToArray()) + (c.Value.Failed ? " FALHOU" : "")).ToArray()); }
        public void TestTuner(double hz) { if (hz < 0) { CloseTuner(); return; } testTone = hz; if (tuner == null) OpenTuner(ins[0]); } public string TunerSays() { return tuner == null ? "fechado" : tuner.Report(); }
        public void Focus(bool inside) { background = !inside; ApplyFocus(); } public void TestAdd(string start) { AddInput(mics.First(m => m.Name.StartsWith(start))); } public void TestRec() { ToggleRec(); } public void TestOpen(int n) { if (n < 0) ShowPrefs(); else ShowInput(ins[n]); } public void TestScroll(double y) { ((ScrollViewer)body.Parent).ScrollToVerticalOffset(y); } public void TestClose() { CloseDrawer(); } public void TestSet(string k, string v) { cfg.Set(k, v); Theme(); } public void TestSplit() { line.Pos = line.End / 2; Split(); } public void TestPlay() { line.Pos = 0; TogglePlay(); }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] a)
        {
            string here = AppDomain.CurrentDomain.BaseDirectory; int t = Array.IndexOf(a, "--teste"); bool first; // --teste pasta : roteiro automatico, fora da tela, mudo
            using (var mx = new Mutex(true, t < 0 ? "ViolaoLimpo.App" : "ViolaoLimpo.Teste", out first))
            {
                if (!first) { if (t < 0) MessageBox.Show("O Violão Limpo já está aberto.", "Violão Limpo"); return; }
                Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; var app = new Application(); Action<string> log = delegate(string s) { try { File.AppendAllText(Path.Combine(t < 0 ? here : a[t + 1], t < 0 ? "erros.txt" : "log.txt"), s + "\r\n"); } catch (IOException) { } };
                app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e) { log("ERRO " + DateTime.Now + " " + e.Exception); if (t < 0) MessageBox.Show(e.Exception.Message, "Violão Limpo"); e.Handled = true; };
                Config c; string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Violão Limpo"); if (t < 0) c = new Config(Path.Combine(here, "config.ini")); else { c = new Config(Path.Combine(a[t + 1], "config.ini")); root = Path.Combine(a[t + 1], "gravacoes"); }
                var ui = new Ui(c, root, t >= 0); if (t >= 0) { ui.W.WindowStartupLocation = WindowStartupLocation.Manual; ui.W.Left = -20000; ui.W.ShowActivated = false; ui.W.ShowInTaskbar = false; if (a.Length > t + 2 && a[t + 2] == "afinador") TunerScript(ui, a[t + 1], log); else if (a.Length > t + 2 && a[t + 2] == "canal") ChanScript(ui, a[t + 1], log); else if (a.Length > t + 2 && a[t + 2] == "espera") Go(new List<KeyValuePair<double, Action>> { new KeyValuePair<double, Action>(2, delegate { log("antes: " + ui.Chans()); ui.TestChan(1); }), new KeyValuePair<double, Action>(2.5, delegate { ui.Shot(Path.Combine(a[t + 1], "espera.png")); ui.TestCable("Line 1"); }), new KeyValuePair<double, Action>(7, delegate { log("depois: " + ui.Chans()); ui.Shot(Path.Combine(a[t + 1], "chegou.png")); ui.W.Close(); }) }, log); else Script(ui, a[t + 1], log); }
                ui.W.Loaded += delegate { ui.W.Dispatcher.BeginInvoke(new Action(ui.PowerOn), DispatcherPriority.ApplicationIdle); }; app.Run(ui.W);
            }
        }
        static void Script(Ui ui, string dir, Action<string> log)
        {
            var steps = new List<KeyValuePair<double, Action>>(); Action<double, Action> at = delegate(double s, Action f) { steps.Add(new KeyValuePair<double, Action>(s, f)); }; Func<string, string> png = delegate(string n) { return Path.Combine(dir, n + ".png"); };
            at(2, delegate { ui.TestAdd("Microfone"); }); at(4, delegate { log("com 2 entradas: " + ui.Report()); ui.TestRec(); }); at(7, delegate { ui.Shot(png("gravando")); ui.Focus(false); }); at(9, delegate { log("em outro programa, gravando: " + ui.Report()); ui.Focus(true); }); at(11, delegate { log("de volta: " + ui.Report()); ui.TestRec(); }); at(12, delegate { ui.TestSplit(); });
            at(13, delegate { ui.Shot(png("timeline")); ui.TestPlay(); }); at(14, delegate { log("tocando: " + ui.Report()); ui.TestPlay(); ui.Focus(false); }); at(15.5, delegate { log("em outro programa: " + ui.Report()); ui.TestSet("fundo", "1"); ui.Focus(false); }); at(17, delegate { log("soltar tudo: " + ui.Report()); ui.Focus(true); }); at(18.5, delegate { log("de volta: " + ui.Report()); ui.TestOpen(1); }); at(19.5, delegate { ui.Shot(png("entrada1")); ui.TestScroll(620); }); at(20, delegate { ui.Shot(png("entrada2")); ui.TestOpen(-1); }); at(20.5, delegate { ui.Shot(png("prefs")); ui.TestClose(); ui.TestSet("tema", "escuro"); }); at(21.5, delegate { ui.Shot(png("escuro")); log("fim: " + ui.Report()); ui.W.Close(); });
            Go(steps, log);
        }
        static void TunerScript(Ui ui, string dir, Action<string> log)
        {
            var s = new List<KeyValuePair<double, Action>>(); Action<double, Action> at = delegate(double t, Action f) { s.Add(new KeyValuePair<double, Action>(t, f)); }; Func<string, string> png = delegate(string n) { return Path.Combine(dir, n + ".png"); };
            at(2, delegate { ui.Shot(png("cartao")); ui.TestTuner(0); }); at(4, delegate { log("vazio: " + ui.TunerSays()); ui.Shot(png("vazio")); ui.TestTuner(107.5); }); at(5.5, delegate { log("grave: " + ui.TunerSays()); ui.Shot(png("grave")); ui.TestTuner(148.5); }); at(6.5, delegate { log("aguda: " + ui.TunerSays()); });
            var hz = new[] { 82.4, 110, 146.8, 196, 246.9, 329.6 }; for (int k = 0; k < 6; k++) { int n = k; at(7 + n, delegate { ui.TestTuner(hz[n]); }); } at(13, delegate { log("afinada: " + ui.TunerSays()); ui.Shot(png("afinada")); ui.TestTuner(0); }); at(15.5, delegate { log("fim: " + ui.TunerSays()); ui.TestSet("tema", "claro"); }); at(16, delegate { ui.Shot(png("claro")); ui.TestTuner(-1); log("fechou: " + ui.TunerSays()); ui.W.Close(); }); Go(s, log);
        }
        static void ChanScript(Ui ui, string dir, Action<string> log)
        {
            var s = new List<KeyValuePair<double, Action>>(); Action<double, Action> at = delegate(double t, Action f) { s.Add(new KeyValuePair<double, Action>(t, f)); }; Func<string, string> png = delegate(string n) { return Path.Combine(dir, n + ".png"); };
            at(2, delegate { log("inicio: " + ui.Chans()); ui.Shot(png("inicio")); ui.TestCable("CABLE"); ui.TestChan(0); }); at(2.5, delegate { ui.Shot(png("criar")); log("criar 1: " + ui.TestCreate(0, "Meu violao")); ui.TestSend(1, "CABLE"); ui.TestChan(1); }); at(3.5, delegate { log("juntos: " + ui.Chans()); ui.Shot(png("juntos")); log("nome repetido: " + ui.TestCreate(1, "meu violao")); log("criar 2 sem cabo: " + ui.TestCreate(1, "Minha voz")); }); at(4.5, delegate { log("esperando: " + ui.Chans()); ui.Shot(png("falta")); ui.TestCable("CABLE-A"); });
            at(9, delegate { log("cabo instalado: " + ui.Chans()); ui.Shot(png("pronto")); log("renomear: " + ui.TestName(1, "Voz limpa") + ", vazio: " + ui.TestName(1, "")); ui.TestClose(); }); at(10, delegate { log("renomeado: " + ui.Chans()); ui.Shot(png("cartoes")); ui.TestSend(0, ""); }); at(11, delegate { log("violao parou: " + ui.Chans()); ui.TestSet("tema", "claro"); ui.TestChan(1); }); at(12, delegate { ui.Shot(png("claro")); log("fim: " + ui.Report()); ui.W.Close(); }); Go(s, log);
        }
        static void Go(List<KeyValuePair<double, Action>> steps, Action<string> log)
        {
            var w = Stopwatch.StartNew(); var tm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) }; tm.Tick += delegate { while (steps.Count > 0 && w.Elapsed.TotalSeconds > steps[0].Key) { var f = steps[0].Value; steps.RemoveAt(0); try { f(); } catch (Exception e) { log("ERRO no roteiro " + e); } } if (steps.Count == 0) tm.Stop(); }; tm.Start();
        }
    }
}
