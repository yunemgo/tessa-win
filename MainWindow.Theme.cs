using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Tessa
{
    /// <summary>
    /// Ayarlar > Tema (mod, renkler, paletler, özel renk, opaklık, köşe, yazı, animasyon) ve
    /// Ayarlar > Genel > Takvim (kompakt durum + maskeli adres düzenleyici).
    ///
    /// Kural: hiçbir seçim başka bir ayarı kendiliğinden değiştirmez.
    ///  - Palet: tüm renkler (seçili tek vurgu rengi ve Windows vurgusu sıfırlanır). Modu değiştirmez.
    ///  - Renkler (tek renk): sadece vurgu (AccentOverride; Özel'de özel vurgu).
    ///  - Özel renk: sadece seçili hedef (Arka plan/Kart/Vurgu/Yazı); renk birebir uygulanır.
    ///  - Mod: paletin koyu/açık sürümü (Derive). Özel renkler türetilmez; uyuşmazsa "Açık/Koyu moda geç" önerisi.
    /// Ham renkler (RawTheme) ayara yazılır; saydamlık ve okunurluk sadece ekrana çizerken uygulanır (ResolveTheme).
    /// Kullanıcının seçtiği yazı/vurgu okunurluk için değiştirilmez: "Okunması zor · Düzelt" uyarısı çıkar.
    /// </summary>
    public partial class MainWindow
    {
        bool _themeUiReady;
        string _role = "Accent";
        Theme _shown;          // ekranda uygulanan (çözümlenmiş) tema
        string _readIssue;     // kullanıcının seçtiği renklerde okunurluk sorunu
        ColorPicker _picker;
        DateTime _lastLive = DateTime.MinValue;

        /// <summary>"Renkler" satırı: sadece vurgu. İlk 8'i eski temaların vurguları.</summary>
        static readonly (string Hex, string Name)[] AccentColors =
        {
            ("#B9A5FF", "Lavanta"), ("#7DD3FC", "Okyanus"), ("#86EFC5", "Mint"), ("#F9A8D4", "Gül"),
            ("#FDC49B", "Şeftali"), ("#E4E4EA", "Gri"), ("#7C68EE", "Mor"), ("#E08A4F", "Turuncu"),
            ("#F87171", "Kırmızı"), ("#FBBF24", "Sarı"),
        };

        static readonly string[] PickColors =
        {
            "#F87171", "#FB923C", "#FBBF24", "#A3E635", "#34D399", "#2DD4BF", "#38BDF8", "#60A5FA",
            "#818CF8", "#A78BFA", "#E879F9", "#F472B6", "#FFFFFF", "#D4D4D8", "#52525B", "#18181B",
        };

        bool IsCustom => _settings.Theme == Theme.CustomName && _settings.CustomTheme != null;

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

        bool WantLight => _settings.ThemeMode == "Light" || (_settings.ThemeMode == "System" && WindowsIsLight());

        /// <summary>Ham tema: palet (moda göre sürümü) ya da özel renkler + vurgu seçimi. Saydamlık/okunurluk yok.</summary>
        Theme RawTheme()
        {
            var b = FindBase(_settings.Theme);
            var t = IsCustom || b.IsLight == WantLight ? b.Clone() : b.Derive(WantLight);
            if (_settings.UseWinAccent) { var wa = WindowsAccent(); if (wa != null) t.Accent = wa; }
            else if (!IsCustom && !string.IsNullOrEmpty(_settings.AccentOverride)) t.Accent = _settings.AccentOverride;
            return t;
        }

        /// <summary>Ham temanın dört temel rengi (kart opak; saydamlık uygulanmadığı için her seferinde aynı).</summary>
        PaletteCore RawCore(string name = "") => RawTheme().Core(name);

        bool UserAccent => !_settings.UseWinAccent && (IsCustom || !string.IsNullOrEmpty(_settings.AccentOverride));

        /// <summary>Ekranda görünecek tema: ham tema + opaklık + okunurluk (kullanıcının seçtiği renklere dokunmadan).</summary>
        Theme ResolveTheme(out string issue)
        {
            var t = RawTheme();
            t.SetOpacity(_settings.Opacity > 0 ? _settings.Opacity : t.OpacityPercent);
            t.EnsureReadable(fixFg: !IsCustom, fixAccent: !UserAccent);
            issue = IsCustom || UserAccent ? t.ReadIssue() : null;
            return t;
        }

        /// <summary>Kaydedilmiş görünüm ayarlarını uygular (açılışta ve her değişiklikte; anında önizleme).</summary>
        void ApplyLook(bool save)
        {
            if (string.IsNullOrEmpty(_settings.ThemeMode))
                _settings.ThemeMode = FindBase(_settings.Theme).IsLight ? "Light" : "Dark";
            _shown = ResolveTheme(out _readIssue);
            _shown.Apply(Resources);
            _full?.ApplyColors(_shown);
            Look.Apply(Resources, _settings.Corners, _settings.FontScale, _settings.AnimSpeed);
            Island.CornerRadius = _expanded ? new CornerRadius(0, 0, Look.IslandOpenR, Look.IslandOpenR)
                                            : new CornerRadius(0, 0, Look.IslandClosedR, Look.IslandClosedR);
            if (save) _settings.Save();
            if (_calCells[0] != null) RenderCalendar();
            RefreshThemeUi();
        }

        // ---------- Arayüz ----------
        static TextBlock CheckMark(double size)
        {
            var t = new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            };
            return t;
        }

        /// <summary>Yuvarlak renk noktası: seçiliyken dış halka ve ✓.</summary>
        Grid Dot(string hex, double size, string tip, string autoId, Action click)
        {
            var c = Theme.C(hex);
            var ring = new Border { Width = size + 6, Height = size + 6, CornerRadius = new CornerRadius((size + 6) / 2), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent };
            var fill = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = new SolidColorBrush(c),
                BorderThickness = new Thickness(1),
            };
            fill.SetResourceReference(Border.BorderBrushProperty, "Line");
            var mark = CheckMark(size * 0.5);
            mark.Foreground = Theme.Lum(c) > 0.4 ? Brushes.Black : Brushes.White;
            var g = new Grid { Margin = new Thickness(0, 0, 3, 3), Cursor = Cursors.Hand, ToolTip = tip, Tag = hex, Background = Brushes.Transparent };
            g.Children.Add(ring); g.Children.Add(fill); g.Children.Add(mark);
            System.Windows.Automation.AutomationProperties.SetAutomationId(g, autoId);
            g.MouseLeftButtonUp += (s, e) => click();
            return g;
        }

        static void MarkDot(Grid g, bool on, Brush ringBrush)
        {
            ((Border)g.Children[0]).BorderBrush = on ? ringBrush : Brushes.Transparent;
            g.Children[2].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        void BuildThemeUi()
        {
            ThemePanel.Children.Clear();
            int i = 0;
            foreach (var (hex, nm) in AccentColors)
            {
                var h = hex;
                ThemePanel.Children.Add(Dot(hex, 24, nm + " (sadece vurgu rengi)", "Acc" + i++, () => PickAccent(h)));
            }

            PalettePanel.Children.Clear();
            foreach (var t in Theme.Palettes) PalettePanel.Children.Add(PaletteCard(t, mine: false));
            BuildMyPalettes();

            ColorPanel.Children.Clear();
            i = 0;
            foreach (var hex in PickColors)
            {
                var h = hex;
                ColorPanel.Children.Add(Dot(hex, 16, hex, "Col" + i++, () => SetRoleColor(h, save: true)));
            }

            if (_picker == null)
            {
                _picker = new ColorPicker();
                _picker.Changing += c =>
                {
                    if ((DateTime.Now - _lastLive).TotalMilliseconds < 30) return; // sürüklerken anında önizleme, en sık ~30 ms
                    _lastLive = DateTime.Now;
                    SetRoleColor(Theme.Hex(c), save: false);
                };
                _picker.Committed += c => SetRoleColor(Theme.Hex(c), save: true);
                PickerHost.Child = _picker;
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

        /// <summary>Küçük önizleme kartı: arka plan, kart, vurgu ve "Aa" yazısı paletin kendi renkleriyle; seçiliyken çerçeve ve ✓.</summary>
        FrameworkElement PaletteCard(Theme t, bool mine, string label = null, Action click = null)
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
            // Seçili işareti: sağ üstte vurgu renginde küçük daire içinde ✓
            var badge = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 3, 0), Visibility = Visibility.Collapsed,
                Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 9,
                                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            badge.SetResourceReference(Border.BackgroundProperty, "Accent");
            ((TextBlock)badge.Child).SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
            g.Children.Add(badge);
            var frame = new Border
            {
                Background = new SolidColorBrush(bg), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2),
                Child = g, Tag = t.Name, Cursor = Cursors.Hand,
            };
            var text = new TextBlock
            {
                Text = label ?? t.Name, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Width = 62, Margin = new Thickness(0, 2, 0, 0),
            };
            text.SetResourceReference(TextBlock.FontSizeProperty, "F9");
            text.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            var box = new StackPanel { Margin = new Thickness(0, 0, 4, 6), Tag = t.Name, Cursor = Cursors.Hand, ToolTip = label ?? t.Name, Background = Brushes.Transparent };
            box.Children.Add(frame);
            box.Children.Add(text);
            System.Windows.Automation.AutomationProperties.SetAutomationId(box, "Pal_" + t.Name);
            var name = t.Name;
            box.MouseLeftButtonUp += (s, e) => { if (click != null) click(); else PickTheme(name); };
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
            // Özel renkler varsa en başta "Özel" kartı: palete geçtikten sonra özel renklere geri dönülebilsin
            if (_settings.CustomTheme != null)
                MyPalettePanel.Children.Add(PaletteCard(Theme.FromCore(_settings.CustomTheme), mine: false, "Özel",
                    () => { _settings.Theme = Theme.CustomName; _settings.AccentOverride = null; ApplyLook(save: true); }));
            foreach (var p in _settings.MyPalettes) MyPalettePanel.Children.Add(PaletteCard(Theme.FromCore(p), mine: true));
            MyPalettePanel.Visibility = MyPalettePanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Seçili işaretleri, ad, renk seçici, hex, uyarı ve opaklık yazısı.</summary>
        void RefreshThemeUi()
        {
            if (ThemePanel == null || _shown == null || _picker == null) return;
            var mark = new SolidColorBrush(Theme.C(_shown.Accent));
            var fgMark = new SolidColorBrush(Theme.C(_shown.Fg));

            // Renkler: seçili vurgu
            string selAccent = _settings.UseWinAccent ? null : IsCustom ? _settings.CustomTheme.Accent : _settings.AccentOverride;
            foreach (Grid g in ThemePanel.Children)
                MarkDot(g, selAccent != null && string.Equals((string)g.Tag, selAccent, StringComparison.OrdinalIgnoreCase), fgMark);
            // Özel renklerde "paletin rengi" yok: düğme yerinde kalır (liste kaymasın), pasif olur
            PaletteAccentBtn.IsEnabled = !IsCustom;
            PaletteAccentBtn.Opacity = IsCustom ? 0.45 : 1;
            PaletteAccentBtn.ToolTip = IsCustom ? "Özel renklerde vurguyu Renkler ya da Özel renk > Vurgu ile seç" : "Vurgu rengini seçili paletin kendi rengine döndürür";
            PaletteAccentBtn.Style = (Style)FindResource(!IsCustom && !_settings.UseWinAccent && string.IsNullOrEmpty(_settings.AccentOverride) ? "AccentBtn" : "PillBtn");

            // Paletler (Özel kartı dahil)
            foreach (var panel in new[] { PalettePanel, MyPalettePanel })
                foreach (StackPanel sp in panel.Children)
                {
                    bool on = (string)sp.Tag == _settings.Theme || (IsCustom && (string)sp.Tag == Theme.CustomName && sp.ToolTip as string == "Özel");
                    var frame = (Border)sp.Children[0];
                    frame.BorderBrush = on ? mark : Brushes.Transparent;
                    ((Grid)frame.Child).Children[3].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                }

            string name = _settings.Theme;
            if (!IsCustom && !_settings.UseWinAccent && !string.IsNullOrEmpty(_settings.AccentOverride))
                name += " · " + (AccentColors.FirstOrDefault(a => string.Equals(a.Hex, _settings.AccentOverride, StringComparison.OrdinalIgnoreCase)).Name ?? "özel vurgu");
            if (_settings.UseWinAccent) name += " · Windows vurgusu";
            ThemeName.Text = name;
            ThemeName.ToolTip = name;

            _themeUiReady = false;
            OpacitySlider.Value = _shown.OpacityPercent;
            OpacityText.Text = "%" + _shown.OpacityPercent;
            var cur = RoleColor(_role);
            _picker.SetColor(Theme.C(cur));
            foreach (Grid g in ColorPanel.Children)
                MarkDot(g, string.Equals((string)g.Tag, cur, StringComparison.OrdinalIgnoreCase), fgMark);
            HexPreview.Background = new SolidColorBrush(Theme.C(cur));
            if (!HexBox.IsKeyboardFocused) { HexBox.Text = cur; HexWarn.Text = ""; }
            _themeUiReady = true;

            // Uyarı ve mod önerisi
            bool customLight = IsCustom && FindBase(Theme.CustomName).IsLight;
            bool modeMismatch = IsCustom && customLight != WantLight;
            ReadWarnText.Text = _readIssue != null ? "Okunması zor: " + _readIssue.ToLowerInvariant() : modeMismatch
                ? (customLight ? "Arka plan açık ama mod Koyu." : "Arka plan koyu ama mod Açık.") : "";
            FixReadBtn.Visibility = _readIssue != null ? Visibility.Visible : Visibility.Collapsed;
            ModeSuggestBtn.Content = customLight ? "Açık moda geç" : "Koyu moda geç";
            ModeSuggestBtn.Visibility = modeMismatch ? Visibility.Visible : Visibility.Collapsed;
            ReadWarn.Visibility = _readIssue != null || modeMismatch ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Seçili hedefin ham rengi (okunurluk düzeltmesi olmadan): kullanıcı ne seçtiyse o.</summary>
        string RoleColor(string role)
        {
            var core = RawCore();
            return role switch { "Bg" => core.Bg, "Card" => core.Card, "Fg" => core.Fg, _ => core.Accent };
        }

        void SetModeRadios()
        {
            _themeUiReady = false;
            (_settings.ThemeMode == "Light" ? ModeLight : _settings.ThemeMode == "System" ? ModeSystem : ModeDark).IsChecked = true;
            _themeUiReady = true;
        }

        /// <summary>Palet: tüm renkler. Tek vurgu seçimi ve Windows vurgusu sıfırlanır; mod aynen kalır.</summary>
        void PickTheme(string name)
        {
            _settings.Theme = name;
            _settings.AccentOverride = null;
            _settings.UseWinAccent = false;
            WinAccentCheck.IsChecked = false;
            ApplyLook(save: true);
        }

        /// <summary>Renkler: sadece vurgu. null = paletin kendi vurgusu.</summary>
        void PickAccent(string hex)
        {
            _settings.UseWinAccent = false; // seçilen vurgu görünsün diye (vurgu ayarının kendisi)
            WinAccentCheck.IsChecked = false;
            if (IsCustom) { if (hex != null) _settings.CustomTheme.Accent = hex; }
            else _settings.AccentOverride = hex;
            ApplyLook(save: true);
        }

        void PaletteAccent_Click(object s, RoutedEventArgs e) => PickAccent(null);

        void ThemeMode_Checked(object s, RoutedEventArgs e)
        {
            if (!_themeUiReady) return;
            _settings.ThemeMode = (string)((FrameworkElement)s).Tag;
            ApplyLook(save: true);
        }

        void ModeSuggest_Click(object s, RoutedEventArgs e)
        {
            _settings.ThemeMode = FindBase(Theme.CustomName).IsLight ? "Light" : "Dark";
            SetModeRadios();
            ApplyLook(save: true);
        }

        /// <summary>"Düzelt": seçilen yazı/vurgu rengini en yakın okunur tona çeker (sadece basınca).</summary>
        void FixRead_Click(object s, RoutedEventArgs e)
        {
            var t = RawTheme();
            t.SetOpacity(_settings.Opacity > 0 ? _settings.Opacity : t.OpacityPercent);
            t.EnsureReadable(fixFg: true, fixAccent: true);
            string fg = Theme.Hex(Theme.C(t.Core("").Fg)), acc = t.Core("").Accent;
            if (IsCustom) { _settings.CustomTheme.Fg = fg; _settings.CustomTheme.Accent = acc; }
            else if (!string.IsNullOrEmpty(_settings.AccentOverride)) _settings.AccentOverride = acc;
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
                SetRoleColor(t.ToUpperInvariant(), save: true);
            }
            else HexWarn.Text = t.Length >= 7 ? "Geçersiz" : "";
        }

        /// <summary>
        /// Özel renk: sadece seçili hedef (arka plan/kart/vurgu/yazı) değişir, renk birebir uygulanır; sonuç "Özel".
        /// Başlangıç: zaten Özel'se kayıtlı özel renkler, değilse görünen paletin ham renkleri (mod sürümü + vurgu seçimi).
        /// </summary>
        void SetRoleColor(string hex, bool save)
        {
            var src = IsCustom ? _settings.CustomTheme : RawCore(Theme.CustomName);
            var core = new PaletteCore { Name = Theme.CustomName, Bg = src.Bg, Card = src.Card, Accent = src.Accent, Fg = src.Fg };
            switch (_role)
            {
                case "Bg": core.Bg = hex; break;
                case "Card": core.Card = hex; break;
                case "Fg": core.Fg = hex; break;
                default:
                    core.Accent = hex;
                    // Vurgu seçildi: Windows vurgusu açıksa seçilen renk görünmezdi
                    if (_settings.UseWinAccent) { _settings.UseWinAccent = false; WinAccentCheck.IsChecked = false; }
                    break;
            }
            bool wasCustomCard = _settings.CustomTheme != null;
            _settings.CustomTheme = core;
            _settings.Theme = Theme.CustomName;
            _settings.AccentOverride = null; // vurgu seçimi özel renklerin içine alındı (görünüm aynı)
            if (!wasCustomCard) BuildMyPalettes();
            ApplyLook(save);
            if (save) BuildMyPalettes(); // "Özel" kartının önizlemesi güncel olsun
            if (save) RefreshThemeUi();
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
            var core = RawCore(name); // ham renkler: okunurluk düzeltmesi ve saydamlık karışmaz
            _settings.MyPalettes.RemoveAll(p => p.Name == name);
            _settings.MyPalettes.Add(core);
            _settings.Theme = name;
            _settings.AccentOverride = null; // vurgu paletin içinde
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
                _settings.CustomTheme = RawCore(Theme.CustomName);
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
