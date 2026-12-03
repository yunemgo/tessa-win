using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Tessa
{
    /// <summary>Odak istatistiği: gün başına biten seans ve odak süresi. %AppData%\Tessa\focus.json, son 90 gün.</summary>
    sealed class FocusStats
    {
        public class Day
        {
            public int Sessions { get; set; }
            public double Seconds { get; set; }
        }

        public Dictionary<string, Day> Days { get; set; } = new Dictionary<string, Day>();

        static string FilePath => System.IO.Path.Combine(Settings.Dir, "focus.json");
        DateTime _lastSave = DateTime.Now;

        public static FocusStats Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<FocusStats>(File.ReadAllText(FilePath)) ?? new FocusStats();
            }
            catch { }
            return new FocusStats();
        }

        public void Save()
        {
            _lastSave = DateTime.Now;
            try
            {
                var cut = DateTime.Today.AddDays(-90).ToString("yyyy-MM-dd");
                foreach (var k in Days.Keys.Where(k => string.CompareOrdinal(k, cut) < 0).ToList()) Days.Remove(k);
                Directory.CreateDirectory(Settings.Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        /// <summary>Çalışırken 30 sn'de bir kaydeder (Tessa kapanırsa en fazla 30 sn kaybolur).</summary>
        public void SaveIfDue() { if ((DateTime.Now - _lastSave).TotalSeconds >= 30) Save(); }

        public Day Get(DateTime d)
        {
            var k = d.ToString("yyyy-MM-dd");
            if (!Days.TryGetValue(k, out var day)) Days[k] = day = new Day();
            return day;
        }

        public Day Peek(DateTime d) => Days.TryGetValue(d.ToString("yyyy-MM-dd"), out var day) ? day : new Day();

        /// <summary>"45 dk", "1 sa 15 dk".</summary>
        public static string Dur(double seconds)
        {
            int m = (int)(seconds / 60);
            if (m < 60) return m + " dk";
            return m % 60 == 0 ? $"{m / 60} sa" : $"{m / 60} sa {m % 60} dk";
        }
    }

    /// <summary>
    /// Tam ekran sayaç: seçilen monitörü kaplar, sadece sayaç, ilerleme çizgisi, seans noktaları ve konu.
    /// Esc ile kapanır. Renkler temadan türetilir (Flip koyu, Flip açık, Minimal).
    /// </summary>
    sealed class FocusFullWindow : Window
    {
        readonly FlipClock _clock;
        readonly StackPanel _dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock _task = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
        };
        readonly Border _progFill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
        readonly Grid _prog = new Grid { Height = 4, Margin = new Thickness(0, 34, 0, 0) };
        readonly Viewbox _clockBox;
        readonly string _screen;
        readonly IntPtr _islandHwnd;
        public string StyleName { get; }

        public FocusFullWindow(string style, Theme t, string screen, IntPtr islandHwnd)
        {
            StyleName = style; _screen = screen; _islandHwnd = islandHwnd;
            Title = "Tessa odak";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            Topmost = true; ShowInTaskbar = true;
            Icon = Application.Current.MainWindow?.Icon;
            ApplyColors(t);

            _clock = new FlipClock(new FlipKeys { Card = "FsCard", Fg = "FsFg", Split = "FsBg", Sep = "FsSep", Minimal = style == "Minimal" });
            _clockBox = new Viewbox { Child = _clock, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };

            var track = new Border { CornerRadius = new CornerRadius(2) };
            track.SetResourceReference(Border.BackgroundProperty, "FsTrack");
            _progFill.SetResourceReference(Border.BackgroundProperty, "FsAccent");
            _prog.Children.Add(track); _prog.Children.Add(_progFill);
            _dots.Margin = new Thickness(0, 34, 0, 0);
            _task.Margin = new Thickness(0, 26, 0, 0);
            _task.SetResourceReference(TextBlock.ForegroundProperty, "FsSub");

            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            col.Children.Add(_clockBox);
            col.Children.Add(_prog);
            col.Children.Add(_dots);
            col.Children.Add(_task);
            var root = new Grid();
            root.SetResourceReference(Panel.BackgroundProperty, "FsBg");
            root.Children.Add(col);
            Content = root;

            SizeChanged += (s, e) => Layout(e.NewSize);
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            SourceInitialized += (s, e) => PlaceOnScreen();
            Loaded += (s, e) => { Activate(); Focus(); };
        }

        void Layout(Size sz)
        {
            // Sayaç ekran genişliğinin ~%62'si, yüksekliğin en fazla ~%42'si
            double w = sz.Width * 0.62, h = sz.Height * 0.42;
            _clockBox.Width = w; _clockBox.MaxHeight = h;
            _prog.Width = Math.Min(w, sz.Width * 0.5);
            _task.FontSize = Math.Max(18, sz.Height * 0.035);
            _task.MaxWidth = sz.Width * 0.8;
            foreach (var d in _dots.Children.OfType<FrameworkElement>()) { d.Width = d.Height = Math.Max(12, sz.Height * 0.02); d.Margin = new Thickness(d.Width * 0.7, 0, d.Width * 0.7, 0); }
            _dotSize = Math.Max(12, sz.Height * 0.02);
        }
        double _dotSize = 12;

        /// <summary>Ekranı kaplar: seçilen monitör, yoksa adanın monitörü (piksel olarak).</summary>
        void PlaceOnScreen()
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            var sc = screens.FirstOrDefault(x => x.DeviceName == _screen) ?? System.Windows.Forms.Screen.FromHandle(_islandHwnd);
            var b = sc.Bounds;
            var h = new WindowInteropHelper(this).Handle;
            SetWindowPos(h, new IntPtr(-1), b.X, b.Y, b.Width, b.Height, 0x0040);
        }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        static Color Opq(Color c) => Color.FromRgb(c.R, c.G, c.B);
        static Color Mix(Color a, Color b, double t) =>
            Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
        static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        /// <summary>Tema renklerinden bu stilin renkleri. Koyu/açık stil temanın türü ne olursa olsun kendi zeminini korur.</summary>
        public void ApplyColors(Theme t)
        {
            var themeBg = Theme.Over(Theme.C(t.Bg), Colors.Black);
            var fg = Opq(Theme.C(t.Fg));
            var accent = Opq(Theme.C(t.Accent));
            bool light = t.IsLight;
            Color bg, card, text, sub, acc;
            switch (StyleName)
            {
                case "FlipLight":
                    bg = light ? themeBg : Mix(themeBg, Colors.White, 0.9);
                    card = Mix(bg, Colors.White, 0.75);
                    text = light ? fg : Mix(themeBg, Colors.Black, 0.35);
                    acc = Theme.Ratio(accent, bg) >= 3 ? accent : Mix(accent, Colors.Black, 0.45);
                    break;
                case "Minimal":
                    bg = themeBg; card = bg; text = fg; acc = accent;
                    break;
                default: // FlipDark
                    bg = light ? Mix(themeBg, Colors.Black, 0.88) : Mix(themeBg, Colors.Black, 0.35);
                    card = Mix(bg, Colors.White, 0.08);
                    text = light ? Mix(themeBg, Colors.White, 0.9) : fg;
                    acc = Theme.Ratio(accent, bg) >= 3 ? accent : Mix(accent, Colors.White, 0.5);
                    break;
            }
            sub = Mix(text, bg, 0.4);
            Resources["FsBg"] = B(bg);
            Resources["FsCard"] = B(card);
            Resources["FsFg"] = B(text);
            Resources["FsSub"] = B(sub);
            Resources["FsSep"] = B(StyleName == "Minimal" ? acc : sub);
            Resources["FsAccent"] = B(acc);
            Resources["FsTrack"] = B(Mix(bg, text, 0.12));
            Resources["FsDotOff"] = B(Mix(bg, text, 0.18));
        }

        /// <summary>dots &lt; 0: nokta yok (Serbest). label: konu ya da "Mola".</summary>
        public void Update(TimeSpan left, double progress, int done, int dots, bool current, string label, bool animate, bool breakPhase)
        {
            _clock.SetTime(left, animate);
            _progFill.Width = Math.Max(0, Math.Min(1, progress)) * (_prog.ActualWidth > 0 ? _prog.ActualWidth : _prog.Width);
            _progFill.SetResourceReference(Border.BackgroundProperty, breakPhase ? "FsSub" : "FsAccent");
            if (_dots.Children.Count != Math.Max(0, dots))
            {
                _dots.Children.Clear();
                for (int i = 0; i < dots; i++)
                    _dots.Children.Add(new Ellipse { Width = _dotSize, Height = _dotSize, Margin = new Thickness(_dotSize * 0.7, 0, _dotSize * 0.7, 0) });
            }
            for (int i = 0; i < _dots.Children.Count; i++)
            {
                var e = (Ellipse)_dots.Children[i];
                e.SetResourceReference(Shape.FillProperty, i < done ? "FsAccent" : "FsDotOff");
                e.StrokeThickness = i == done && current ? 2 : 0;
                e.SetResourceReference(Shape.StrokeProperty, "FsAccent");
            }
            _task.Text = label ?? "";
            _task.Visibility = string.IsNullOrWhiteSpace(label) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
