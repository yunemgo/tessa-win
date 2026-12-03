using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Tessa
{
    /// <summary>Ayarlar > Tema (mod, renkler, paletler, özel renk, saydamlık, köşe, yazı, animasyon) ve
    /// Ayarlar > Genel > Takvim (kompakt durum + maskeli adres düzenleyici).</summary>
    public partial class MainWindow
    {
        bool _themeUiReady;
        string _role = "Accent";
        Theme _shown; // şu an uygulanmış (çözümlenmiş) tema

        static readonly string[] PickColors =
        {
            "#F87171", "#FB923C", "#FBBF24", "#A3E635", "#34D399", "#2DD4BF", "#38BDF8", "#60A5FA",
            "#818CF8", "#A78BFA", "#E879F9", "#F472B6", "#FFFFFF", "#D4D4D8", "#52525B", "#18181B",
        };

        // ---------- Çözümleme ----------
        Theme FindBase(string name)
        {
            if (name == Theme.CustomName && _settings.CustomTheme != null) return Theme.FromCore(_settings.CustomTheme);
            var mine = _settings.MyPalettes.FirstOrDefault(p => p.Name == name);
            if (mine != null) return Theme.FromCore(mine);
            return Theme.All.FirstOrDefault(t => t.Name == name)
                ?? Theme.Palettes.FirstOrDefault(t => t.Name == name)
                ?? Theme.All[0];
        }

        static bool WindowsIsLight()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
            }
            catch { return false; }
        }

        static string WindowsAccent()
        {
            try
            {
                var c = new global::Windows.UI.ViewManagement.UISettings().GetColorValue(global::Windows.UI.ViewManagement.UIColorType.Accent);
                return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            }
            catch { return null; }
        }

        /// <summary>Ayarlardan ekranda görünecek temayı üretir: mod, Windows vurgusu, saydamlık, okunurluk.</summary>
        Theme ResolveTheme()
        {
            var b = FindBase(_settings.Theme);
            bool wantLight = _settings.ThemeMode == "Light" || (_settings.ThemeMode == "System" && WindowsIsLight());
            var t = b.IsLight == wantLight ? b.Clone() : b.Derive(wantLight);
            if (_settings.UseWinAccent) { var wa = WindowsAccent(); if (wa != null) t.Accent = wa; }
            // Opak kartlı paletlerde kart da adayla aynı saydamlıkta olur
            t.SetOpacity(_settings.Opacity > 0 ? _settings.Opacity : t.OpacityPercent);
            t.EnsureReadable();
            return t;
        }

        /// <summary>Kaydedilmiş görünüm ayarlarını uygular (açılışta ve her değişiklikte; anında önizleme).</summary>
        void ApplyLook(bool save)
        {
            if (string.IsNullOrEmpty(_settings.ThemeMode))
                _settings.ThemeMode = FindBase(_settings.Theme).IsLight ? "Light" : "Dark";
            _shown = ResolveTheme();
            _shown.Apply(Resources);
            Look.Apply(Resources, _settings.Corners, _settings.FontScale, _settings.AnimSpeed);
            Island.CornerRadius = _expanded ? new CornerRadius(0, 0, Look.IslandOpenR, Look.IslandOpenR)
                                            : new CornerRadius(0, 0, Look.IslandClosedR, Look.IslandClosedR);
            if (save) _settings.Save();
            if (_calCells[0] != null) RenderCalendar();
            RefreshThemeUi();
        }

        // ---------- Arayüz ----------
        void BuildThemeUi()
        {
            ThemePanel.Children.Clear();
            foreach (var t in Theme.All)
            {
                var bg = Theme.C(t.Bg); bg.A = 255;
                var sw = new Border
                {
                    Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 6, 6),
                    Background = new SolidColorBrush(bg), BorderThickness = new Thickness(2.5), Cursor = Cursors.Hand,
                    Tag = t.Name, ToolTip = t.Name,
                    Child = new System.Windows.Shapes.Ellipse
                    {
                        Width = 11, Height = 11, Fill = new SolidColorBrush(Theme.C(t.Accent)),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                var name = t.Name;
                sw.MouseLeftButtonUp += (s, e) => PickTheme(name);
                ThemePanel.Children.Add(sw);
            }

            PalettePanel.Children.Clear();
            foreach (var t in Theme.Palettes) PalettePanel.Children.Add(PaletteCard(t, mine: false));
            BuildMyPalettes();

            ColorPanel.Children.Clear();
            foreach (var hex in PickColors)
            {
                var c = new Border
                {
                    Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 5, 5),
                    Background = new SolidColorBrush(Theme.C(hex)), Cursor = Cursors.Hand, ToolTip = hex,
                    BorderThickness = new Thickness(1),
                };
                c.SetResourceReference(Border.BorderBrushProperty, "Line");
                var h = hex;
                c.MouseLeftButtonUp += (s, e) => SetCustomColor(h);
                ColorPanel.Children.Add(c);
            }

            _themeUiReady = false;
            (_settings.ThemeMode == "Light" ? ModeLight : _settings.ThemeMode == "System" ? ModeSystem : ModeDark).IsChecked = true;
            (_settings.Corners == "Az" ? CornAz : _settings.Corners == "Cok" ? CornCok : CornNormal).IsChecked = true;
            (_settings.FontScale == "Small" ? FontSmall : _settings.FontScale == "Large" ? FontLarge : FontNormal).IsChecked = true;
            (_settings.AnimSpeed == "Fast" ? AnimFast : _settings.AnimSpeed == "Off" ? AnimOff : AnimNormal).IsChecked = true;
            WinAccentCheck.IsChecked = _settings.UseWinAccent;
            _themeUiReady = true;
            RefreshThemeUi();
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (_settings.ThemeMode == "System" || _settings.UseWinAccent)
                    Dispatcher.BeginInvoke(new Action(() => ApplyLook(save: false)));
            };
        }

        /// <summary>Küçük önizleme kartı: arka plan, kart, vurgu ve "Aa" yazısı paletin kendi renkleriyle.</summary>
        FrameworkElement PaletteCard(Theme t, bool mine)
        {
            var bg = Theme.C(t.Bg); bg.A = 255;
            var card = Theme.Over(Theme.C(t.Card), bg);
            var g = new Grid { Width = 58, Height = 40 };
            g.Children.Add(new Border
            {
                Width = 34, Height = 14, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(card),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(5, 0, 0, 5),
            });
            g.Children.Add(new Border
            {
                Width = 12, Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Theme.C(t.Accent)),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 5, 8),
            });
            g.Children.Add(new TextBlock
            {
                Text = "Aa", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Theme.C(t.Fg)),
                Margin = new Thickness(6, 3, 0, 0),
            });
            var frame = new Border
            {
                Background = new SolidColorBrush(bg), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2),
                Child = g, Tag = t.Name, Cursor = Cursors.Hand,
            };
            var label = new TextBlock
            {
                Text = t.Name, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Width = 62, Margin = new Thickness(0, 2, 0, 0),
            };
            label.SetResourceReference(TextBlock.FontSizeProperty, "F9");
            label.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            var box = new StackPanel { Margin = new Thickness(0, 0, 4, 6), Tag = t.Name, Cursor = Cursors.Hand, ToolTip = t.Name, Background = Brushes.Transparent };
            box.Children.Add(frame);
            box.Children.Add(label);
            System.Windows.Automation.AutomationProperties.SetAutomationId(box, "Pal_" + t.Name);
            var name = t.Name;
            box.MouseLeftButtonUp += (s, e) => PickTheme(name);
            if (mine)
            {
                var del = new MenuItem { Header = "Sil" };
                del.Click += (s, e) => DeletePalette(name);
                box.ContextMenu = new ContextMenu { Items = { del } };
            }
            return box;
        }

        void BuildMyPalettes()
        {
            MyPalettePanel.Children.Clear();
            foreach (var p in _settings.MyPalettes) MyPalettePanel.Children.Add(PaletteCard(Theme.FromCore(p), mine: true));
            MyPalettePanel.Visibility = _settings.MyPalettes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Seçili tema işareti, ad, renk kutusu, saydamlık yazısı.</summary>
        void RefreshThemeUi()
        {
            if (ThemePanel == null || _shown == null) return;
            var mark = new SolidColorBrush(Theme.C(_shown.Accent));
            foreach (Border b in ThemePanel.Children)
                b.BorderBrush = (string)b.Tag == _settings.Theme ? mark : Brushes.Transparent;
            foreach (var panel in new[] { PalettePanel, MyPalettePanel })
                foreach (StackPanel sp in panel.Children)
                    ((Border)sp.Children[0]).BorderBrush = (string)sp.Tag == _settings.Theme ? mark : Brushes.Transparent;
            ThemeName.Text = _settings.Theme;
            _themeUiReady = false;
            OpacitySlider.Value = _shown.OpacityPercent;
            OpacityText.Text = "%" + _shown.OpacityPercent;
            var cur = RoleColor(_role);
            HexPreview.Background = new SolidColorBrush(Theme.C(cur));
            if (!HexBox.IsKeyboardFocused) { HexBox.Text = cur; HexWarn.Text = ""; }
            _themeUiReady = true;
        }

        string RoleColor(string role)
        {
            var core = _shown.Core("");
            return role switch { "Bg" => core.Bg, "Card" => core.Card, "Fg" => core.Fg, _ => core.Accent };
        }

        void PickTheme(string name)
        {
            _settings.Theme = name;
            // Paletin kendi türü (açık/koyu) seçilir; "Windows'a uy" seçiliyse o kalır
            if (_settings.ThemeMode != "System")
                _settings.ThemeMode = FindBase(name).IsLight ? "Light" : "Dark";
            _themeUiReady = false;
            (_settings.ThemeMode == "Light" ? ModeLight : _settings.ThemeMode == "System" ? ModeSystem : ModeDark).IsChecked = true;
            _themeUiReady = true;
            ApplyLook(save: true);
        }

        void ThemeMode_Checked(object s, RoutedEventArgs e)
        {
            if (!_themeUiReady) return;
            _settings.ThemeMode = (string)((FrameworkElement)s).Tag;
            ApplyLook(save: true);
        }

        void Look_Checked(object s, RoutedEventArgs e)
        {
            if (!_themeUiReady) return;
            var rb = (RadioButton)s;
            var v = (string)rb.Tag;
            if (rb.GroupName == "corn") _settings.Corners = v;
            else if (rb.GroupName == "fsz") _settings.FontScale = v;
            else _settings.AnimSpeed = v;
            ApplyLook(save: true);
        }

        void Role_Checked(object s, RoutedEventArgs e)
        {
            _role = (string)((FrameworkElement)s).Tag;
            if (HexBox != null) HexBox.Text = "";
            RefreshThemeUi();
        }

        void WinAccent_Click(object s, RoutedEventArgs e)
        {
            _settings.UseWinAccent = WinAccentCheck.IsChecked == true;
            ApplyLook(save: true);
        }

        void Opacity_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_themeUiReady) return;
            _settings.Opacity = (int)Math.Round(e.NewValue);
            OpacityText.Text = "%" + _settings.Opacity;
            ApplyLook(save: true);
        }

        void HexBox_TextChanged(object s, TextChangedEventArgs e)
        {
            if (!_themeUiReady || !HexBox.IsKeyboardFocused) return;
            var t = HexBox.Text.Trim();
            if (!t.StartsWith("#")) t = "#" + t;
            if (t.Length == 7 && System.Text.RegularExpressions.Regex.IsMatch(t, "^#[0-9A-Fa-f]{6}$"))
            {
                HexWarn.Text = "";
                SetCustomColor(t.ToUpperInvariant());
            }
            else HexWarn.Text = t.Length >= 7 ? "Geçersiz" : "";
        }

        /// <summary>Görünen temanın seçili rolünü (arka plan/kart/vurgu/yazı) değiştirir; sonuç "Özel" tema olur.</summary>
        void SetCustomColor(string hex)
        {
            var core = _shown.Core(Theme.CustomName);
            switch (_role)
            {
                case "Bg": core.Bg = hex; break;
                case "Card": core.Card = hex; break;
                case "Fg": core.Fg = hex; break;
                default: core.Accent = hex; _settings.UseWinAccent = false; WinAccentCheck.IsChecked = false; break;
            }
            _settings.CustomTheme = core;
            _settings.Theme = Theme.CustomName;
            if (_settings.ThemeMode != "System")
                _settings.ThemeMode = Theme.FromCore(core).IsLight ? "Light" : "Dark";
            _themeUiReady = false;
            (_settings.ThemeMode == "Light" ? ModeLight : _settings.ThemeMode == "System" ? ModeSystem : ModeDark).IsChecked = true;
            _themeUiReady = true;
            ApplyLook(save: true);
            if (_role == "Fg" && !string.Equals(_shown.Core("").Fg, hex, StringComparison.OrdinalIgnoreCase))
                HexWarn.Text = "Okunur olsun diye ayarlandı";
        }

        void SavePalette_Click(object s, RoutedEventArgs e)
        {
            string suggested = "Paletim " + (_settings.MyPalettes.Count + 1);
            _confirming = true;
            string name;
            try { name = AskText("Palet adı", suggested); }
            finally { _confirming = false; }
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (name == Theme.CustomName || Theme.All.Any(t => t.Name == name) || Theme.Palettes.Any(t => t.Name == name))
                name += " (benim)";
            var core = _shown.Core(name);
            _settings.MyPalettes.RemoveAll(p => p.Name == name);
            _settings.MyPalettes.Add(core);
            _settings.Theme = name;
            BuildMyPalettes();
            ApplyLook(save: true);
            Note("Palet kaydedildi");
        }

        void DeletePalette(string name)
        {
            _settings.MyPalettes.RemoveAll(p => p.Name == name);
            if (_settings.Theme == name)
            {
                // Silinen palet seçiliyse aynı renkler "Özel" olarak kalır, görünüm değişmez
                _settings.CustomTheme = _shown.Core(Theme.CustomName);
                _settings.Theme = Theme.CustomName;
            }
            BuildMyPalettes();
            ApplyLook(save: true);
        }

        /// <summary>Kodla oluşturulan öğelerdeki sabit 9-13 px yazı boyutlarını "Yazı boyutu" ayarına bağlar.</summary>
        static void BindFonts(DependencyObject root)
        {
            if (root == null) return;
            if (root is FrameworkElement fe && fe.ReadLocalValue(TextElement.FontSizeProperty) is double v
                && v >= 9 && v <= 13 && v == Math.Floor(v))
                fe.SetResourceReference(TextElement.FontSizeProperty, "F" + (int)v);
            foreach (var child in LogicalTreeHelper.GetChildren(root))
                if (child is DependencyObject d) BindFonts(d);
        }

        // ---------- Takvim (kompakt) ----------
        List<string> _calEdit = new List<string>();
        readonly HashSet<int> _calReveal = new HashSet<int>();
        DateTime _calOkAt = DateTime.MinValue;
        string _calMsg = "";

        /// <summary>"2 takvim bağlı · Son senkron 03:07"; senkron sorunluysa mesajı da yazar.</summary>
        void UpdateCalStatus(string msg = null)
        {
            if (msg != null)
            {
                _calMsg = msg;
                if (msg.StartsWith("Senkron:")) _calOkAt = DateTime.Now;
            }
            int n = _settings.CalendarUrls.Count;
            string st;
            if (n == 0) st = "Takvim bağlı değil";
            else
            {
                st = n + " takvim bağlı";
                if (_calOkAt != DateTime.MinValue) st += " · Son senkron " + _calOkAt.ToString("HH:mm");
                if (!string.IsNullOrEmpty(_calMsg) && !_calMsg.StartsWith("Senkron:")) st += " · " + _calMsg;
            }
            CalSettingsStatus.Text = st;
        }

        static string MaskUrl(string u)
        {
            const int head = 24, tail = 10;
            if (u.Length <= head + tail + 3) return u.Length <= 8 ? new string('•', u.Length) : u.Substring(0, 4) + "•••" + u.Substring(u.Length - 3);
            return u.Substring(0, head) + "•••••" + u.Substring(u.Length - tail);
        }

        void CalEdit_Click(object s, RoutedEventArgs e)
        {
            if (CalEditPanel.Visibility == Visibility.Visible) { CalCancel_Click(s, e); return; }
            _calEdit = new List<string>(_settings.CalendarUrls);
            _calReveal.Clear();
            CalNewBox.Text = "";
            RenderCalRows();
            CalEditPanel.Visibility = Visibility.Visible;
            CalEditBtn.Content = "Kapat";
        }

        void CalCancel_Click(object s, RoutedEventArgs e)
        {
            CalEditPanel.Visibility = Visibility.Collapsed;
            CalEditBtn.Content = "Düzenle";
            _calReveal.Clear();
            CalRows.Children.Clear(); // açık adresler ekranda kalmasın
        }

        void RenderCalRows()
        {
            CalRows.Children.Clear();
            if (_calEdit.Count == 0)
            {
                var none = new TextBlock { Text = "Henüz adres yok.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
                none.SetResourceReference(TextBlock.FontSizeProperty, "F11");
                none.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                CalRows.Children.Add(none);
                return;
            }
            var icons = (FontFamily)FindResource("Icons");
            for (int i = 0; i < _calEdit.Count; i++)
            {
                int idx = i;
                bool open = _calReveal.Contains(i);
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var del = new Button { Content = "", FontFamily = icons, Width = 24, Height = 24, Margin = new Thickness(2, 0, 0, 0), ToolTip = "Bu adresi sil" };
                del.SetResourceReference(FrameworkElement.StyleProperty, "IconBtn");
                del.FontSize = 9;
                del.Click += (s, e) => { _calEdit.RemoveAt(idx); _calReveal.Clear(); RenderCalRows(); };
                var eye = new Button { Content = open ? "" : "", FontFamily = icons, Width = 24, Height = 24, Margin = new Thickness(4, 0, 0, 0),
                                       ToolTip = open ? "Gizle" : "Adresin tamamını göster" };
                eye.SetResourceReference(FrameworkElement.StyleProperty, "IconBtn");
                eye.FontSize = 11;
                System.Windows.Automation.AutomationProperties.SetAutomationId(eye, "CalEye" + i);
                eye.Click += (s, e) => { if (!_calReveal.Remove(idx)) _calReveal.Add(idx); RenderCalRows(); };
                DockPanel.SetDock(del, Dock.Right);
                DockPanel.SetDock(eye, Dock.Right);
                row.Children.Add(del);
                row.Children.Add(eye);
                var tb = new TextBlock { Text = open ? _calEdit[i] : MaskUrl(_calEdit[i]), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                tb.SetResourceReference(TextBlock.FontSizeProperty, "F11");
                row.Children.Add(tb);
                CalRows.Children.Add(row);
            }
        }

        void CalAdd_Click(object s, RoutedEventArgs e) => AddCalFromBox();

        void CalNewBox_KeyDown(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { AddCalFromBox(); e.Handled = true; }
        }

        /// <summary>Yapıştırılan adres hemen listeye geçer ve maskelenir (kutuda açık durmaz).</summary>
        void CalNewBox_TextChanged(object s, TextChangedEventArgs e)
        {
            var t = CalNewBox.Text.Trim();
            if (t.StartsWith("http", StringComparison.OrdinalIgnoreCase) && t.Length > 30 && e.Changes.Any(c => c.AddedLength > 20))
                Dispatcher.BeginInvoke(new Action(AddCalFromBox));
        }

        void AddCalFromBox()
        {
            var parts = CalNewBox.Text.Split(new[] { '\n', '\r', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0 && !_calEdit.Contains(x)).ToList();
            CalNewBox.Text = "";
            if (parts.Count == 0) return;
            _calEdit.AddRange(parts);
            RenderCalRows();
        }
    }
}
