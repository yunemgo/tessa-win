using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Tessa
{
    /// <summary>
    /// Odak arka plan sesi: kullanıcının 3 ses slotu (♪ paneli). Dosya %AppData%\Tessa\sounds içine kopyalanır,
    /// sadece çalarken açılır (FocusAudio). Seçim: Kapalı ya da bir slot. Çal düğmesi zamanlayıcıdan bağımsız önizleme.
    /// </summary>
    public partial class MainWindow
    {
        sealed class SlotUi
        {
            public Border Row;
            public RadioButton Radio;
            public TextBox Name;
            public TextBlock Info;
            public Button Play, Pick, Del, Add;
            public FrameworkElement Full;
        }

        readonly SlotUi[] _slotUi = new SlotUi[3];
        readonly string[] _slotErr = new string[3];   // "Açılamadı" ya da "Ekleniyor..." (oturumluk)
        int _previewSlot = -1;
        DateTime _deactAt = DateTime.MinValue;

        static readonly string GlyphPlay = ((char)0xE768).ToString(), GlyphStop = ((char)0xE71A).ToString();
        static string DefaultSlotName(int i) => "Ses " + (i + 1);
        string SlotName(int i) => string.IsNullOrWhiteSpace(_settings.FocusSlots[i].Name) ? DefaultSlotName(i) : _settings.FocusSlots[i].Name.Trim();
        bool SlotFull(int i) => !string.IsNullOrEmpty(_settings.FocusSlots[i].File);
        string SlotPath(int i) => SlotFull(i) ? System.IO.Path.Combine(Settings.SoundsDir, _settings.FocusSlots[i].File) : null;
        int SelectedSlot => _settings.FocusBg is "S1" or "S2" or "S3" ? _settings.FocusBg[1] - '1' : -1;

        void InitSounds()
        {
            for (int i = 0; i < 3; i++) { _slotUi[i] = BuildSlot(i); SlotList.Children.Add(_slotUi[i].Row); }
            RefreshSlots();
            BgBreakCheck.IsChecked = _settings.FocusBgBreak;

            _audio.Failed += path => Dispatcher.BeginInvoke(new Action(() => SoundFailed(path)));
            Deactivated += (s, e) => _deactAt = DateTime.Now;
            // Panel kendiliğinden kapanmaz (dosya sürüklemek için Gezgin'e geçilebilsin): ada içinde başka yere tıklanınca kapanır
            PreviewMouseDown += (s, e) =>
            {
                if (SoundPop.IsOpen && !SoundBtn.IsMouseOver && !(SoundPop.Child?.IsMouseOver ?? false)) SoundPop.IsOpen = false;
            };
            _ = Task.Run(CleanSounds);
        }

        /// <summary>Ada açıkken panel açık sayılsın mı (TryCollapse). Tessa'dan 30 sn uzak kalınca sayılmaz.</summary>
        bool SoundPopHolds => SoundPop.IsOpen && (IsActive || SoundPop.IsMouseOver || (DateTime.Now - _deactAt).TotalSeconds < 30);

        SlotUi BuildSlot(int i)
        {
            var u = new SlotUi();
            var dot = (Style)SlotList.FindResource("Dot");
            var iconBtn = (Style)FindResource("IconBtn");

            u.Radio = new RadioButton { Style = dot, Tag = "S" + (i + 1), Margin = new Thickness(0, 0, 8, 0) };
            u.Radio.Checked += FocusBg_Checked;
            AutomationId(u.Radio, $"Slot{i}Radio");

            u.Name = new TextBox { Style = (Style)FindResource("Box"), Width = double.NaN, Height = 26, Margin = new Thickness(0), TextAlignment = TextAlignment.Left, MaxLength = 40 };
            u.Name.SetResourceReference(FontSizeProperty, "F12");
            u.Name.PreviewMouseDown += (s, e) => { if (!IsActive) Activate(); };   // popup içindeki kutuya yazılabilsin
            u.Name.TextChanged += (s, e) => { if (!_fLoading) SaveSlotName(i); };   // yazarken kaydedilir (panel kapansa da kaybolmaz)
            u.Name.LostKeyboardFocus += (s, e) => CommitSlotName(i);
            u.Name.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Escape) { CommitSlotName(i); Keyboard.ClearFocus(); e.Handled = true; }
            };
            u.Name.ToolTip = "Adı değiştirmek için tıkla";
            AutomationId(u.Name, $"Slot{i}Name");

            u.Info = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 2, 0, 0) };
            u.Info.SetResourceReference(FontSizeProperty, "F10");
            AutomationId(u.Info, $"Slot{i}Info");

            Button Icon(string glyph, string tip, string id, RoutedEventHandler click)
            {
                var b = new Button { Style = iconBtn, Content = glyph, Width = 26, Height = 26, FontSize = 11, Margin = new Thickness(4, 0, 0, 0), ToolTip = tip };
                b.Click += click;
                AutomationId(b, id);
                return b;
            }
            u.Play = Icon(GlyphPlay, "Dinle", $"Slot{i}Play", (s, e) => TogglePreview(i));
            u.Pick = Icon(((char)0xE838).ToString(), "Dosya seç", $"Slot{i}Pick", (s, e) => PickSound(i));
            u.Del = Icon(((char)0xE711).ToString(), "Kaldır", $"Slot{i}Del", (s, e) => RemoveSound(i));

            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            mid.Children.Add(u.Name);
            mid.Children.Add(u.Info);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            btns.Children.Add(u.Play); btns.Children.Add(u.Pick); btns.Children.Add(u.Del);

            var full = new Grid();
            full.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            full.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            full.Children.Add(mid);
            Grid.SetColumn(btns, 1); full.Children.Add(btns);
            u.Full = full;

            // Boş slot: "Ses ekle"
            var addText = new StackPanel { Orientation = Orientation.Horizontal };
            addText.Children.Add(new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            addText.Children.Add(new TextBlock { Text = "Ses ekle", VerticalAlignment = VerticalAlignment.Center });
            u.Add = new Button { Style = (Style)FindResource("PillBtn"), Content = addText, HorizontalAlignment = HorizontalAlignment.Stretch,
                                 HorizontalContentAlignment = HorizontalAlignment.Left, Height = 30, ToolTip = "Ses dosyası seç (ya da buraya sürükle)" };
            u.Add.Click += (s, e) => PickSound(i);
            AutomationId(u.Add, $"Slot{i}Add");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(u.Radio);
            Grid.SetColumn(full, 1); grid.Children.Add(full);
            Grid.SetColumn(u.Add, 1); grid.Children.Add(u.Add);

            u.Row = new Border { Child = grid, Padding = new Thickness(6, 5, 6, 5), Margin = new Thickness(0, 0, 0, 4), AllowDrop = true,
                                 Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent };
            u.Row.SetResourceReference(Border.CornerRadiusProperty, "RBox");
            u.Row.DragEnter += (s, e) => SlotDragOver(i, e);
            u.Row.DragOver += (s, e) => SlotDragOver(i, e);
            u.Row.DragLeave += (s, e) => SlotDragHighlight(i, false);
            u.Row.Drop += (s, e) =>
            {
                SlotDragHighlight(i, false);
                e.Handled = true;
                if (DroppedFile(e) is string f) _ = AddSoundAsync(i, f);
            };
            return u;
        }

        static void AutomationId(DependencyObject d, string id) => System.Windows.Automation.AutomationProperties.SetAutomationId(d, id);

        static string DroppedFile(DragEventArgs e) =>
            e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length == 1 && File.Exists(f[0]) ? f[0] : null;

        void SlotDragOver(int i, DragEventArgs e)
        {
            bool ok = DroppedFile(e) != null;
            e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            SlotDragHighlight(i, ok);
        }

        void SlotDragHighlight(int i, bool on)
        {
            var r = _slotUi[i].Row;
            if (on) { r.SetResourceReference(Border.BorderBrushProperty, "Accent"); r.SetResourceReference(Border.BackgroundProperty, "AccentSoft"); }
            else { r.BorderBrush = Brushes.Transparent; r.Background = Brushes.Transparent; }
        }

        void RefreshSlots()
        {
            bool wasLoading = _fLoading;
            _fLoading = true;
            try
            {
                int sel = SelectedSlot;
                if (sel < 0) BgOff.IsChecked = true;
                for (int i = 0; i < 3; i++)
                {
                    var u = _slotUi[i];
                    bool full = SlotFull(i);
                    u.Full.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
                    u.Add.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
                    u.Radio.IsEnabled = full;
                    u.Radio.IsChecked = sel == i;
                    if (!u.Name.IsKeyboardFocused) u.Name.Text = SlotName(i);

                    string err = _slotErr[i];
                    if (!full && err == "Açılamadı")
                    {
                        // Eklenmek istenen dosya açılamadı: boş slotta göster
                        ((TextBlock)((StackPanel)u.Add.Content).Children[1]).Text = "Ses ekle · Açılamadı";
                    }
                    else ((TextBlock)((StackPanel)u.Add.Content).Children[1]).Text = err == "Ekleniyor..." ? "Ekleniyor..." : "Ses ekle";

                    if (err == "Açılamadı")
                    {
                        u.Info.Text = "Açılamadı";
                        u.Info.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                        u.Info.FontWeight = FontWeights.SemiBold;
                    }
                    else
                    {
                        u.Info.Text = err == "Ekleniyor..." ? "Ekleniyor..." : _settings.FocusSlots[i].Source;
                        u.Info.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                        u.Info.FontWeight = FontWeights.Normal;
                    }
                    u.Info.Visibility = string.IsNullOrEmpty(u.Info.Text) ? Visibility.Collapsed : Visibility.Visible;
                    u.Info.ToolTip = err == "Açılamadı" ? "Dosya bozuk ya da Windows bu biçimi açamıyor. Başka bir dosya seç." : u.Info.Text;
                    bool playing = _previewSlot == i;
                    u.Play.Content = playing ? GlyphStop : GlyphPlay;
                    u.Play.ToolTip = playing ? "Durdur" : "Dinle";
                }
            }
            finally { _fLoading = wasLoading; }
        }

        void SaveSlotName(int i)
        {
            var t = (_slotUi[i].Name.Text ?? "").Trim();
            var name = t.Length == 0 || t == DefaultSlotName(i) ? "" : t;
            if (name == (_settings.FocusSlots[i].Name ?? "")) return;
            _settings.FocusSlots[i].Name = name;
            _settings.Save();
        }

        /// <summary>Kutudan çıkınca: kaydet, boş bırakıldıysa varsayılan adı göster.</summary>
        void CommitSlotName(int i)
        {
            SaveSlotName(i);
            if (_slotUi[i].Name.Text != SlotName(i)) _slotUi[i].Name.Text = SlotName(i);
        }

        void TogglePreview(int i)
        {
            _previewSlot = _previewSlot == i ? -1 : i;
            if (_previewSlot >= 0) _slotErr[i] = null;
            UpdateBgAudio();
            RefreshSlots();
        }

        void SoundPop_Closed(object s, EventArgs e)
        {
            if (_previewSlot < 0) return;
            _previewSlot = -1;
            UpdateBgAudio();
            RefreshSlots();
        }

        void SoundPop_KeyDown(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !(Keyboard.FocusedElement is TextBox)) { SoundPop.IsOpen = false; e.Handled = true; }
        }

        void SoundFailed(string path)
        {
            for (int i = 0; i < 3; i++)
                if (SlotFull(i) && string.Equals(SlotPath(i), path, StringComparison.OrdinalIgnoreCase))
                {
                    _slotErr[i] = "Açılamadı";
                    if (_previewSlot == i) _previewSlot = -1;
                }
            RefreshSlots();
            UpdateBgAudio(); // önizleme bozuk çıktıysa odak sesi geri gelsin (açılamayanı yeniden denemez)
        }

        void PickSound(int i)
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = $"{SlotName(i)} için ses dosyası",
                Filter = "Ses dosyaları|*.mp3;*.m4a;*.aac;*.wav;*.ogg;*.oga;*.opus;*.flac;*.wma|Tüm dosyalar|*.*",
            };
            bool? ok;
            _confirming = true;
            try { ok = d.ShowDialog(this); }
            finally { _confirming = false; }
            if (ok == true) _ = AddSoundAsync(i, d.FileName);
        }

        async Task AddSoundAsync(int i, string src)
        {
            if (_slotErr[i] == "Ekleniyor...") return;
            _slotErr[i] = "Ekleniyor...";
            RefreshSlots();
            string dest = null;
            bool ok = false;
            try
            {
                var ext = System.IO.Path.GetExtension(src).ToLowerInvariant();
                if (ext.Length > 8 || ext.Length < 2) ext = ".audio";
                Directory.CreateDirectory(Settings.SoundsDir);
                // Benzersiz ad: eski kopya o an çalıyor olsa da yenisi yazılabilsin
                var name = $"slot{i + 1}_{DateTime.Now:yyyyMMdd_HHmmss_fff}{ext}";
                dest = System.IO.Path.Combine(Settings.SoundsDir, name);
                var d = dest;
                ok = await Task.Run(() =>
                {
                    File.Copy(src, d, overwrite: true);
                    try { using var p = LoopPlayer.Open(d); return true; }   // açılabiliyor mu
                    catch { return false; }
                });
                if (!ok) { TryDelete(dest); }
                else
                {
                    if (_previewSlot == i) _previewSlot = -1;
                    var old = SlotPath(i);
                    var slot = _settings.FocusSlots[i];
                    slot.File = name;
                    slot.Source = System.IO.Path.GetFileName(src);
                    if (SelectedSlot < 0) _settings.FocusBg = "S" + (i + 1); // ilk eklenen ses seçili gelsin
                    _settings.Save();
                    UpdateBgAudio(keep: false);
                    if (old != null) _ = Task.Delay(1500).ContinueWith(_ => { TryDelete(old); CleanSounds(); });
                }
            }
            catch
            {
                if (dest != null) TryDelete(dest);
                ok = false;
            }
            _slotErr[i] = ok ? null : "Açılamadı";
            RefreshSlots();
        }

        void RemoveSound(int i)
        {
            bool yes;
            _confirming = true;
            try { yes = Confirm.Ask(this, $"\"{SlotName(i)}\" kaldırılacak. Tessa'daki kopyası da silinir (orijinal dosyana dokunulmaz).", "Kaldır"); }
            finally { _confirming = false; }
            if (!yes) return;
            var old = SlotPath(i);
            if (_previewSlot == i) _previewSlot = -1;
            if (SelectedSlot == i) _settings.FocusBg = "Off";
            _settings.FocusSlots[i] = new SoundSlot();
            _settings.Save();
            _slotErr[i] = null;
            UpdateBgAudio(keep: false);
            RefreshSlots();
            if (old != null) _ = Task.Delay(1500).ContinueWith(_ => { TryDelete(old); CleanSounds(); }); // çalıyorsa önce sussun
        }

        static void TryDelete(string path)
        {
            try { if (path != null && File.Exists(path)) File.Delete(path); } catch { }
        }

        /// <summary>sounds klasöründe hiçbir slotun kullanmadığı kopyaları siler (silinemeyen eski kopyalar için).
        /// Sadece klasör listesi okunur, ses dosyası açılmaz.</summary>
        void CleanSounds()
        {
            try
            {
                if (!Directory.Exists(Settings.SoundsDir)) return;
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var s in _settings.FocusSlots.ToArray()) if (!string.IsNullOrEmpty(s?.File)) used.Add(s.File);
                foreach (var f in Directory.GetFiles(Settings.SoundsDir))
                    if (!used.Contains(System.IO.Path.GetFileName(f))) TryDelete(f);
            }
            catch { }
        }

        void BgBreak_Click(object s, RoutedEventArgs e)
        {
            if (_fLoading || _settings == null) return;
            _settings.FocusBgBreak = BgBreakCheck.IsChecked == true;
            _settings.Save();
            UpdateBgAudio();
        }

        /// <summary>Şu an çalması gereken sesi FocusAudio'ya bildirir. keep = false: susarsa kaldığı yer unutulur
        /// (yeni seans baştan başlar).</summary>
        void UpdateBgAudio(bool keep = true)
        {
            if (_settings == null || _slotUi[0] == null) return;
            string path = null;
            if (_previewSlot >= 0) path = SlotPath(_previewSlot);
            else if (SelectedSlot >= 0 && _fRun && (_fPhase == FPhase.Focus || _settings.FocusBgBreak))
                path = SlotPath(SelectedSlot);
            if (path != null && _slotErr.Any(x => x == "Açılamadı") && SlotIndexOf(path) is int k && _slotErr[k] == "Açılamadı" && _previewSlot != k)
                path = null; // açılamadığı biliniyor: her duraklat/devamda yeniden denenmesin
            if (path != null) _audio.Play(path, _settings.FocusBgVol);
            else _audio.Pause(keep);
        }

        int? SlotIndexOf(string path)
        {
            for (int i = 0; i < 3; i++) if (string.Equals(SlotPath(i), path, StringComparison.OrdinalIgnoreCase)) return i;
            return null;
        }
    }
}
