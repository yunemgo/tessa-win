using System.IO;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Tessa
{
    public partial class MainWindow : Window
    {
        // Boyutlar (DIP)
        const double CW = 188, CH = 32;   // kapalı
        const double EW = 780, EH = 292;  // açık
        const int BarCount = 5;

        readonly Settings _settings = Settings.Load();
        readonly MediaService _media;
        readonly AudioMeter _meter = new AudioMeter();
        readonly ObservableCollection<ShelfItem> _shelf = new ObservableCollection<ShelfItem>();
        readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer _collapse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        readonly DispatcherTimer _viz = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };

        readonly ScaleTransform[] _barScale = new ScaleTransform[BarCount];
        readonly double[] _barLvl = new double[BarCount];
        readonly Random _rnd = new Random();

        bool _expanded, _dragOver, _draggingOut;
        DateTime? _timerEnd, _shutdownAt, _sleepAt;
        string _shutdownLabel = "";
        Point _dragStart;
        ShelfItem _dragItem;
        int _pollCounter;
        readonly BridgeServer _bridge;
        readonly DispatcherTimer _clipDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        string _lastSentHash = ""; DateTime _lastSentAt = DateTime.MinValue;
        string _flash; DateTime _flashUntil, _notifyUntil;
        readonly CalendarService _cal = new CalendarService();
        static readonly System.Globalization.CultureInfo Tr = new System.Globalization.CultureInfo("tr-TR");
        DateTime _calMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        DateTime _calSelected = DateTime.Today;
        DateTime _lastDay = DateTime.Today;
        DateTime _lastCalSync = DateTime.MinValue;
        DateTime _lastUpdCheck = DateTime.MinValue;
        Updater.Info _upd;
        readonly Border[] _calCells = new Border[42];
        readonly TextBlock[] _calNums = new TextBlock[42];
        readonly System.Windows.Shapes.Ellipse[] _calDots = new System.Windows.Shapes.Ellipse[42];

        public MainWindow()
        {
            InitializeComponent();
            _media = new MediaService(Dispatcher);
            _bridge = new BridgeServer(_settings);
            _settings.Save(); // fingerprint kalıcı olsun

            TabHome.IsChecked = true;
            ApplyTheme(Theme.Get(_settings.Theme), save: false);
            BuildThemeSwatches();
            BuildCalendar();
            CalUrls.Text = string.Join(Environment.NewLine, _settings.CalendarUrls);
            _cal.LoadCache(_settings.CalendarUrls.Count);
            RenderCalendar();
            SetupBridge();

            ShelfList.ItemsSource = _shelf;
            foreach (var p in _settings.Shelf) AddToShelf(p, save: false);
            UpdateShelfHint();

            var at = DateTime.Now.AddHours(1);
            AH.Text = at.Hour.ToString("00");
            AM.Text = at.Minute.ToString("00");

            BuildBars();
            StartupCheck.IsChecked = Startup.IsEnabled();

            _tick.Tick += (s, e) => OnTick();
            _tick.Start();
            _collapse.Tick += (s, e) => TryCollapse();
            _viz.Tick += (s, e) => VizTick();
            _viz.Start();

            _media.Changed += UpdateMedia;

            Loaded += async (s, e) =>
            {
                Reposition();
                OnTick();
                try { await _media.InitAsync(); } catch { }
            };
            SourceInitialized += (s, e) => { HideFromAltTab(); RegisterHotkey(); };
            SystemEvents.DisplaySettingsChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Reposition));
        }

        // ---------- Pencere ----------
        void Reposition()
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = 0;
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

        void HideFromAltTab()
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // WS_EX_TOOLWINDOW
        }

        // ---------- Aç / kapa animasyonu ----------
        void Expand()
        {
            _collapse.Stop();
            if (_expanded) return;
            _expanded = true;
            Animate(EW, EH, 420, new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut });
            Island.CornerRadius = new CornerRadius(0, 0, 28, 28);
            Fade(Compact, 0, 120, () => { if (_expanded) Compact.Visibility = Visibility.Collapsed; });
            Expanded.Visibility = Visibility.Visible;
            Fade(Expanded, 1, 260, null, 90);
            SyncVolume();
        }

        void Collapse()
        {
            if (!_expanded) return;
            _expanded = false;
            Animate(CW, CH, 300, new CubicEase { EasingMode = EasingMode.EaseInOut });
            Island.CornerRadius = new CornerRadius(0, 0, 16, 16);
            Fade(Expanded, 0, 120, () => { if (!_expanded) Expanded.Visibility = Visibility.Collapsed; });
            Compact.Visibility = Visibility.Visible;
            Fade(Compact, 1, 200, null, 120);
        }

        void Animate(double w, double h, int ms, IEasingFunction ease)
        {
            var d = TimeSpan.FromMilliseconds(ms);
            Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, d) { EasingFunction = ease });
            Island.BeginAnimation(HeightProperty, new DoubleAnimation(h, d) { EasingFunction = ease });
        }

        static void Fade(UIElement el, double to, int ms, Action done, int delayMs = 0)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
            if (done != null) a.Completed += (s, e) => done();
            el.BeginAnimation(OpacityProperty, a);
        }

        void TryCollapse()
        {
            bool menuOpen = IslandMenu.IsOpen || ShelfMenu.IsOpen;
            bool typing = Keyboard.FocusedElement is TextBox tb && tb.IsKeyboardFocusWithin && IsActive;
            if (Island.IsMouseOver || menuOpen || _dragOver || _draggingOut || typing || DateTime.Now < _notifyUntil) return;
            _collapse.Stop();
            Collapse();
        }

        void Island_MouseEnter(object sender, MouseEventArgs e) => Expand();
        void Island_MouseLeave(object sender, MouseEventArgs e) => _collapse.Start();

        // ---------- Ses çubukları ----------
        void BuildBars()
        {
            for (int i = 0; i < BarCount; i++)
            {
                var sc = new ScaleTransform(1, 0.15);
                _barScale[i] = sc;
                var rect = new System.Windows.Shapes.Rectangle
                {
                    Width = 3, Height = 16, RadiusX = 1.5, RadiusY = 1.5,
                    Margin = new Thickness(1.5, 0, 1.5, 0),
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = sc,
                };
                rect.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
                Bars.Children.Add(rect);
            }
        }

        void VizTick()
        {
            // Açıkken çubuklar görünmüyor: ölçmeye gerek yok
            if (_expanded) { _viz.Interval = TimeSpan.FromMilliseconds(400); return; }

            float peak = _meter.Peak();
            bool active = peak > 0.004f;

            if (!active && Bars.Visibility != Visibility.Visible)
            {
                _viz.Interval = TimeSpan.FromMilliseconds(300); // sessizken yavaş kontrol
                return;
            }

            _viz.Interval = TimeSpan.FromMilliseconds(45);
            Bars.Visibility = Visibility.Visible;

            double level = Math.Sqrt(peak); // küçük sesleri de görünür yap
            bool allLow = true;
            for (int i = 0; i < BarCount; i++)
            {
                double target = active
                    ? Math.Clamp(level * (0.45 + _rnd.NextDouble() * 0.85), 0.15, 1.0)
                    : 0.15;
                _barLvl[i] += (target - _barLvl[i]) * 0.5;
                _barScale[i].ScaleY = _barLvl[i];
                if (_barLvl[i] > 0.17) allLow = false;
            }
            if (!active && allLow) Bars.Visibility = Visibility.Hidden;
        }

        // ---------- Saniyelik güncelleme ----------
        void OnTick()
        {
            var now = DateTime.Now;
            CompactClock.Text = now.ToString("HH:mm");
            BigClock.Text = now.ToString("d MMMM dddd  ·  HH:mm", Tr);
            if (now.Date != _lastDay) { _lastDay = now.Date; _calSelected = now.Date; _calMonth = new DateTime(now.Year, now.Month, 1); RenderCalendar(); }
            if ((now - _lastCalSync).TotalMinutes >= 15 && _settings.CalendarUrls.Count > 0) _ = SyncCalendar();
            if ((now - _lastUpdCheck).TotalHours >= 6 && _upd == null) _ = CheckUpdateQuiet();

            // Ada açıkken klavyeden değişen sesi de yansıt
            if (_expanded) { SyncVolume(); RefreshBridgeUi(); }

            // Medya event'leri kaçarsa diye 2 sn'de bir yokla (çok ucuz)
            if (++_pollCounter % 2 == 0) _media.Poll();

            string status = "";

            if (_timerEnd.HasValue)
            {
                var left = _timerEnd.Value - now;
                if (left <= TimeSpan.Zero)
                {
                    _timerEnd = null;
                    TimerText.Text = "Süre doldu";
                    SystemSounds.Exclamation.Play();
                    TabTimer.IsChecked = true;
                    Expand();
                    _collapse.Start();
                }
                else
                {
                    TimerText.Text = Fmt(left);
                    status = Fmt(left);
                }
            }

            var target = _shutdownAt ?? _sleepAt;
            if (target.HasValue)
            {
                var left = target.Value - now;
                if (left < TimeSpan.Zero) left = TimeSpan.Zero;
                ShutdownText.Text = Fmt(left);
                ShutdownText.ToolTip = _shutdownLabel;
                if (status.Length == 0) status = Fmt(left);

                if (_sleepAt.HasValue && left == TimeSpan.Zero)
                {
                    _sleepAt = null;
                    ShutdownText.Text = "Planlı değil";
                    SetSuspendState(false, false, false);
                }
            }

            if (_flash != null && now < _flashUntil) status = _flash;
            CompactStatus.Text = status;
        }

        static string Fmt(TimeSpan t) =>
            t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";

        // ---------- Sekmeler ----------
        void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (PageHome == null || PageSettings == null) return;
            PageHome.Visibility = TabHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility = TabSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageShelf.Visibility = TabShelf.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageTimer.Visibility = TabTimer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---------- Medya ----------
        void UpdateMedia()
        {
            bool has = !string.IsNullOrEmpty(_media.Title);
            MediaTitle.Text = has ? _media.Title : "Çalan bir şey yok";
            MediaArtist.Text = _media.Artist;
            MediaApp.Text = _media.AppName;
            PlayBtn.Content = _media.IsPlaying ? "" : "";

            var big = MediaService.ToImage(_media.ArtBytes, 260);
            if (big != null)
            {
                ArtBox.Background = new ImageBrush(big) { Stretch = Stretch.UniformToFill };
                ArtGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                ArtBox.SetResourceReference(Border.BackgroundProperty, "BtnBg");
                ArtGlyph.Visibility = Visibility.Visible;
            }
            OnTick();
        }

        async void Media_Play(object s, RoutedEventArgs e) => await _media.PlayPause();
        async void Media_Next(object s, RoutedEventArgs e) => await _media.Next();
        async void Media_Prev(object s, RoutedEventArgs e) => await _media.Prev();
        // ---------- Ses seviyesi ----------
        bool _volSyncing;

        void SyncVolume()
        {
            var v = _meter.GetVolume();
            if (v < 0) return;
            _volSyncing = true;
            VolSlider.Value = Math.Round(v * 100);
            _volSyncing = false;
            bool muted = _meter.GetMute();
            MuteBtn.Content = muted ? "\uE74F" : "\uE767";
            VolText.Text = muted ? "Kapalı" : $"%{Math.Round(v * 100)}";
        }

        void VolSlider_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_volSyncing || VolText == null) return;
            _meter.SetVolume((float)(e.NewValue / 100.0));
            if (_meter.GetMute() && e.NewValue > 0) _meter.SetMute(false);
            SyncVolume();
        }

        void Vol_Mute(object s, RoutedEventArgs e)
        {
            _meter.SetMute(!_meter.GetMute());
            SyncVolume();
        }

        // ---------- Sürükle-bırak (ada = rafa ekle) ----------
        void Island_DragEnter(object sender, DragEventArgs e)
        {
            if (_draggingOut) return;
            _dragOver = true;
            TabShelf.IsChecked = true;
            Expand();
        }

        void Island_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !_draggingOut ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        void Island_DragLeave(object sender, DragEventArgs e)
        {
            _dragOver = false;
            _collapse.Start();
        }

        void Island_Drop(object sender, DragEventArgs e)
        {
            _dragOver = false;
            if (_draggingOut) return;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (var f in files) AddToShelf(f, save: false);
                SaveShelf();
            }
        }

        // ---------- Raf ----------
        void AddToShelf(string path, bool save = true)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return;
            if (_shelf.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) return;
            _shelf.Add(new ShelfItem(path));
            if (save) SaveShelf();
            UpdateShelfHint();
        }

        void SaveShelf()
        {
            _settings.Shelf = _shelf.Select(x => x.Path).ToList();
            _settings.Save();
            UpdateShelfHint();
        }

        void UpdateShelfHint() => ShelfHint.Visibility = _shelf.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        ShelfItem Selected => ShelfList.SelectedItem as ShelfItem;

        static void OpenPath(string p)
        {
            try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("Açılamadı: " + ex.Message, "Tessa"); }
        }

        void Shelf_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (Selected != null) OpenPath(Selected.Path);
        }

        void Shelf_Open(object s, RoutedEventArgs e) { if (Selected != null) OpenPath(Selected.Path); }

        void Shelf_ShowInFolder(object s, RoutedEventArgs e)
        {
            if (Selected == null) return;
            Process.Start("explorer.exe", $"/select,\"{Selected.Path}\"");
        }

        void Shelf_Remove(object s, RoutedEventArgs e)
        {
            if (Selected == null) return;
            _shelf.Remove(Selected);
            SaveShelf();
        }

        void Shelf_Clear(object s, RoutedEventArgs e)
        {
            _shelf.Clear();
            SaveShelf();
        }

        async void Shelf_SendTablet(object s, RoutedEventArgs e)
        {
            if (Selected == null) return;
            TabShelf.IsChecked = true;
            await SendToTablet(new[] { Selected.Path });
        }

        // Raftan dışarı sürükleme (masaüstüne, Discord'a, tarayıcıya...)
        void Shelf_PreviewDown(object sender, MouseButtonEventArgs e)
        {
            _dragStart = e.GetPosition(null);
            _dragItem = (e.OriginalSource as FrameworkElement)?.DataContext as ShelfItem;
        }

        void Shelf_PreviewMove(object sender, MouseEventArgs e)
        {
            if (_dragItem == null || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(null) - _dragStart;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            _draggingOut = true;
            try
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { _dragItem.Path });
                DragDrop.DoDragDrop(ShelfList, data, DragDropEffects.Copy);
            }
            finally
            {
                _draggingOut = false;
                _dragItem = null;
                _collapse.Start();
            }
        }

        // ---------- Tablet (Tessa Köprüsü: doğrudan bağlantı) ----------
        void Flash(string msg, int seconds = 4)
        {
            _flash = msg;
            _flashUntil = DateTime.Now.AddSeconds(seconds);
            OnTick();
        }

        void Tablet_DragEnter(object sender, DragEventArgs e) => TabletDrop.SetResourceReference(Border.BackgroundProperty, "AccentStrong");
        void Tablet_DragLeave(object sender, DragEventArgs e) => TabletDrop.SetResourceReference(Border.BackgroundProperty, "AccentSoft");

        async void Tablet_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true; // rafa eklenmesin
            _dragOver = false;
            Tablet_DragLeave(sender, e);
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                await SendToTablet(files);
        }

        void SetupBridge()
        {
            _bridge.Received += path => Dispatcher.BeginInvoke(new Action(() => OnReceivedFromTablet(path)));
            _bridge.Paired += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshBridgeUi();
                TabletStatus.Text = "Tablet eşleşti";
                Flash("Tablet eşleşti", 5);
            }));
            var err = _bridge.Start();
            RefreshBridgeUi();
            if (err != null) SyncStatus.Text = err;
            else if (!_bridge.IsPaired) TabletStatus.Text = "Önce tableti eşleştir (Ayarlar)";

            _clipDebounce.Tick += (s, e) => { _clipDebounce.Stop(); AutoSendClipboard(); };
        }

        void RefreshBridgeUi()
        {
            bool paired = _bridge.IsPaired;
            string st;
            if (!paired)
                st = "Eşleşme kodu: " + _bridge.PairCode + "\nPC: " + BridgeServer.LocalIps();
            else if (_bridge.Online)
                st = "Bağlı: " + _bridge.OnlineNames;
            else
                st = "Bekleniyor: " + _bridge.AllNames + " (kapalı ya da ağda değil)";
            if (paired && _bridge.Pending > 0) st += $"\n{_bridge.Pending} dosya sırada";
            if (paired) st += "\nYeni cihaz kodu: " + _bridge.PairCode;
            if (SyncStatus.Text != st) SyncStatus.Text = st;
        }

        void OnReceivedFromTablet(string f)
        {
            AddToShelf(f);
            TabletStatus.Text = "Tabletten geldi: " + Path.GetFileName(f);
            Flash("Tabletten geldi", 5);
            SystemSounds.Asterisk.Play();
            TabShelf.IsChecked = true;
            _notifyUntil = DateTime.Now.AddSeconds(4);
            Expand();
            _collapse.Start();
        }

        static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".heic" };

        /// <summary>Dosyaları köprü kuyruğuna koyar; tablet bağlıysa anında iner, değilse bağlanınca.</summary>
        async Task SendToTablet(IEnumerable<string> files)
        {
            var list = files.Where(File.Exists).ToList();
            if (list.Count == 0) { TabletStatus.Text = "Klasör gönderilemez, dosya seç"; return; }
            if (!_bridge.IsPaired) { TabletStatus.Text = "Önce tableti eşleştir (Ayarlar)"; return; }
            int ok = 0;
            foreach (var f in list)
            {
                TabletStatus.Text = "Hazırlanıyor: " + Path.GetFileName(f);
                try { await Task.Run(() => _bridge.Enqueue(f)); ok++; }
                catch (Exception ex) { TabletStatus.Text = "Hata: " + ex.Message; }
            }
            TabletStatus.Text = _bridge.Online ? $"{ok} dosya tablete gidiyor" : $"{ok} dosya sırada, tablet bağlanınca inecek";
            Flash("Tablete gidiyor");
        }

        void SendImage(byte[] png)
        {
            if (!_bridge.IsPaired) { Flash("Önce tableti eşleştir", 5); return; }
            var name = $"Tessa_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            Task.Run(() => _bridge.EnqueueBytes(name, png));
            _lastSentHash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(png));
            _lastSentAt = DateTime.Now;
            TabletStatus.Text = "Görsel tablete gidiyor";
            Flash("Tablete gidiyor");
        }

        /// <summary>Panodaki dosya(lar) ya da görüntüyü tablete yollar. Ctrl+V (panel odaktayken) ve Ctrl+Alt+V (her yerde).</summary>
        void PasteToTablet()
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    var l = Clipboard.GetFileDropList().Cast<string>().ToList();
                    _ = SendToTablet(l);
                    return;
                }
            }
            catch { }
            var png = ClipboardPng();
            if (png != null) { SendImage(png); return; }
            Flash("Panoda gönderilecek görsel/dosya yok", 3);
        }

        void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && _expanded && !(Keyboard.FocusedElement is TextBox))
            {
                e.Handled = true;
                PasteToTablet();
            }
        }

        // Panoya görüntü düşünce (Win+Shift+S, kopyala...) otomatik gönder
        void AutoSendClipboard()
        {
            if (!_settings.AutoClipboard || _waitingShot) return;
            if (!_bridge.IsPaired || !_bridge.Online) return;
            try { if (Clipboard.ContainsFileDropList()) return; } catch { return; }
            var png = ClipboardPng();
            if (png == null) return;
            var h = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(png));
            if (h == _lastSentHash && (DateTime.Now - _lastSentAt).TotalSeconds < 10) return; // aynı görüntüyü iki kez yollama
            SendImage(png);
        }

        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);

        void ApplyAutoClip()
        {
            var h = new WindowInteropHelper(this).Handle;
            if (_settings.AutoClipboard) AddClipboardFormatListener(h); else RemoveClipboardFormatListener(h);
        }

        void AutoClip_Click(object s, RoutedEventArgs e)
        {
            _settings.AutoClipboard = AutoClipCheck.IsChecked == true;
            _settings.Save();
            ApplyAutoClip();
            Flash(_settings.AutoClipboard ? "Otomatik gönderim açık" : "Otomatik gönderim kapalı", 3);
        }

        void Sync_OpenRoot(object s, RoutedEventArgs e)
        {
            Directory.CreateDirectory(_bridge.InboxDir);
            OpenPath(_bridge.InboxDir);
        }

        void Inbox_Choose(object s, RoutedEventArgs e)
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "Gelen dosyaların klasörü" };
            try { if (Directory.Exists(_bridge.InboxDir)) d.InitialDirectory = _bridge.InboxDir; } catch { }
            if (d.ShowDialog() != true) return;
            try
            {
                Directory.CreateDirectory(d.FolderName);
                _settings.InboxPath = d.FolderName;
                _settings.Save();
                Flash("Gelen klasör değişti", 4);
            }
            catch (Exception ex) { MessageBox.Show("Klasör ayarlanamadı: " + ex.Message, "Tessa"); }
        }

        // ---------- Güncelleme (GitHub Releases) ----------
        async Task CheckUpdateQuiet()
        {
            _lastUpdCheck = DateTime.Now;
            try
            {
                var i = await Updater.LatestAsync();
                if (i != null && i.Build > Updater.Current)
                {
                    _upd = i;
                    UpdateBtn.Content = $"Güncelle (v{i.Build})";
                    Flash("Yeni sürüm var: Ayarlar > Güncelle", 6);
                }
            }
            catch { _lastUpdCheck = DateTime.Now.AddHours(-5.5); } // internet yoksa 30 dk sonra tekrar dene
        }

        async void Update_Click(object s, RoutedEventArgs e)
        {
            try
            {
                if (_upd == null)
                {
                    UpdateBtn.Content = "Denetleniyor...";
                    var i = await Updater.LatestAsync();
                    if (i != null && i.Build > Updater.Current) _upd = i;
                }
                if (_upd == null)
                {
                    UpdateBtn.Content = $"Güncel (v{Updater.Current})";
                    return;
                }
                UpdateBtn.Content = "İndiriliyor...";
                await Updater.DownloadAndRestart(_upd);
            }
            catch (Exception ex)
            {
                _upd = null;
                UpdateBtn.Content = "Hata, tekrar dene";
                Flash("Güncelleme hatası: " + ex.Message, 6);
            }
        }

        void Pair_Reset(object s, RoutedEventArgs e)
        {
            _bridge.Unpair();
            RefreshBridgeUi();
            TabletStatus.Text = "Eşleşme sıfırlandı. Ayarlar'daki kodu tablete gir";
        }

        // ---------- Ekran görüntüsü -> tablet ----------
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        const int HotkeyId = 9001, HotkeyPasteId = 9002;
        bool _waitingShot;

        void RegisterHotkey()
        {
            var h = new WindowInteropHelper(this).Handle;
            RegisterHotKey(h, HotkeyId, 0x0001 | 0x0002 | 0x4000, 0x53); // Ctrl+Alt+S (tekrar etmesin)
            RegisterHotKey(h, HotkeyPasteId, 0x0001 | 0x0002 | 0x4000, 0x56); // Ctrl+Alt+V: panoyu tablete gönder
            AutoClipCheck.IsChecked = _settings.AutoClipboard;
            ApplyAutoClip();
            HwndSource.FromHwnd(h)?.AddHook(WndProc);
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312 && w.ToInt32() == HotkeyId) { _ = ScreenshotToTablet(); handled = true; }
            else if (msg == 0x0312 && w.ToInt32() == HotkeyPasteId) { PasteToTablet(); handled = true; }
            else if (msg == 0x031D) { _clipDebounce.Stop(); _clipDebounce.Start(); } // WM_CLIPBOARDUPDATE
            return IntPtr.Zero;
        }

        async void Screenshot_Click(object s, RoutedEventArgs e) => await ScreenshotToTablet();

        async Task ScreenshotToTablet()
        {
            if (_waitingShot) return;
            _waitingShot = true;
            try
            {
                Collapse();
                uint seq = GetClipboardSequenceNumber();
                Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true });
                Flash("Alanı seç", 60);
                var until = DateTime.Now.AddSeconds(60);
                while (DateTime.Now < until)
                {
                    await Task.Delay(300);
                    if (GetClipboardSequenceNumber() == seq) continue;
                    await Task.Delay(250);
                    var png = ClipboardPng();
                    if (png != null)
                    {
                        SendImage(png);
                        return;
                    }
                    seq = GetClipboardSequenceNumber();
                }
                Flash("SS iptal");
            }
            finally { _waitingShot = false; }
        }

        static byte[] ClipboardPng()
        {
            for (int i = 0; i < 4; i++)
            {
                try
                {
                    // Ekran Alıntısı Aracı panoya PNG de koyuyor: kayıpsız ve şeffaflık sorunu yok
                    if (Clipboard.GetData("PNG") is MemoryStream png) return png.ToArray();
                    if (Clipboard.ContainsImage())
                    {
                        var img = Clipboard.GetImage();
                        if (img == null) return null;
                        using var ms = new MemoryStream();
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(img));
                        enc.Save(ms);
                        return ms.ToArray();
                    }
                    return null;
                }
                catch { System.Threading.Thread.Sleep(60); } // pano başka uygulamada kilitli olabilir
            }
            return null;
        }

        // ---------- Süre okuma ----------
        static int Num(TextBox b)
        {
            var t = b.Text.Trim();
            return int.TryParse(t, out var v) && v >= 0 ? v : 0;
        }

        static TimeSpan ReadHms(TextBox h, TextBox m, TextBox s) =>
            new TimeSpan(Num(h), Num(m), Num(s));

        static void SetHms(string tag, TextBox h, TextBox m, TextBox s)
        {
            var p = tag.Split(':');
            h.Text = p[0]; m.Text = p[1]; s.Text = p[2];
        }

        // ---------- Sayaç ----------
        void TimerPreset_Click(object s, RoutedEventArgs e)
        {
            SetHms((string)((Button)s).Tag, TH, TM, TS);
            TimerStart_Click(s, e);
        }

        void TimerStart_Click(object s, RoutedEventArgs e)
        {
            var d = ReadHms(TH, TM, TS);
            if (d <= TimeSpan.Zero) return;
            _timerEnd = DateTime.Now + d;
            OnTick();
        }

        void TimerStop_Click(object s, RoutedEventArgs e)
        {
            _timerEnd = null;
            TimerText.Text = "00:00";
            OnTick();
        }

        // ---------- PC kapatma ----------
        void Mode_Checked(object s, RoutedEventArgs e)
        {
            if (InPanel == null) return;
            InPanel.Visibility = ModeIn.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            AtPanel.Visibility = ModeAt.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShutdownPreset_Click(object s, RoutedEventArgs e)
        {
            ModeIn.IsChecked = true;
            SetHms((string)((Button)s).Tag, SH, SM, SS);
            ShutdownStart_Click(s, e);
        }

        void ShutdownStart_Click(object s, RoutedEventArgs e)
        {
            DateTime when;
            if (ModeAt.IsChecked == true)
            {
                int h = Num(AH), m = Num(AM), sec = Num(AS);
                if (h > 23 || m > 59 || sec > 59) { ShutdownText.Text = "Saat hatalı"; return; }
                when = DateTime.Today.AddHours(h).AddMinutes(m).AddSeconds(sec);
                if (when <= DateTime.Now) when = when.AddDays(1);
            }
            else
            {
                var d = ReadHms(SH, SM, SS);
                if (d <= TimeSpan.Zero) return;
                when = DateTime.Now + d;
            }

            CancelAll();
            int seconds = Math.Max(1, (int)Math.Round((when - DateTime.Now).TotalSeconds));
            string act;
            if (ActSleep.IsChecked == true)
            {
                _sleepAt = when; // uyku: shutdown.exe desteklemiyor, kendimiz yaparız
                act = "Uyku";
            }
            else
            {
                bool restart = ActRestart.IsChecked == true;
                RunShutdown($"{(restart ? "/r" : "/s")} /t {seconds}");
                _shutdownAt = when;
                act = restart ? "Yeniden başlatma" : "Kapanış";
            }
            _shutdownLabel = $"{act}: {when:dd.MM HH:mm:ss}";
            OnTick();
        }

        void ShutdownCancel_Click(object s, RoutedEventArgs e)
        {
            CancelAll();
            ShutdownText.Text = "Planlı değil";
            OnTick();
        }

        void CancelAll()
        {
            RunShutdown("/a");
            _shutdownAt = null;
            _sleepAt = null;
            _shutdownLabel = "";
        }

        static void RunShutdown(string args)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false });
                p?.WaitForExit(3000);
            }
            catch { }
        }

        [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);

        // ---------- Tema ----------
        void ApplyTheme(Theme t, bool save)
        {
            t.Apply(Resources);
            if (save) { _settings.Theme = t.Name; _settings.Save(); }
            if (ThemeName != null) ThemeName.Text = t.Name;
            if (ThemePanel != null)
                foreach (Border b in ThemePanel.Children)
                    b.BorderBrush = (string)b.Tag == t.Name ? new SolidColorBrush(Theme.C(t.Accent)) : Brushes.Transparent;
            if (_calCells[0] != null) RenderCalendar();
        }

        void BuildThemeSwatches()
        {
            foreach (var t in Theme.All)
            {
                var bg = Theme.C(t.Bg); bg.A = 255;
                var sw = new Border
                {
                    Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 8, 8),
                    Background = new SolidColorBrush(bg), BorderThickness = new Thickness(2.5), Cursor = Cursors.Hand,
                    Tag = t.Name, ToolTip = t.Name,
                    Child = new System.Windows.Shapes.Ellipse
                    {
                        Width = 12, Height = 12, Fill = new SolidColorBrush(Theme.C(t.Accent)),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                var theme = t;
                sw.MouseLeftButtonUp += (s, e) => ApplyTheme(theme, save: true);
                ThemePanel.Children.Add(sw);
            }
            ApplyTheme(Theme.Get(_settings.Theme), save: false);
        }

        // ---------- Takvim ----------
        void BuildCalendar()
        {
            foreach (var h in new[] { "Pt", "Sa", "Ça", "Pe", "Cu", "Ct", "Pz" })
            {
                var tb = new TextBlock { Text = h, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                tb.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                CalGrid.Children.Add(tb);
            }
            for (int i = 0; i < 42; i++)
            {
                var num = new TextBlock { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) };
                var dot = new System.Windows.Shapes.Ellipse { Width = 4, Height = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2) };
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
                var g = new Grid();
                g.Children.Add(num);
                g.Children.Add(dot);
                var cell = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(1), Child = g, Cursor = Cursors.Hand, Background = Brushes.Transparent };
                cell.MouseLeftButtonUp += (s, e) =>
                {
                    var d = (DateTime)((Border)s).Tag;
                    _calSelected = d;
                    if (d.Month != _calMonth.Month || d.Year != _calMonth.Year) _calMonth = new DateTime(d.Year, d.Month, 1);
                    RenderCalendar();
                };
                _calCells[i] = cell; _calNums[i] = num; _calDots[i] = dot;
                CalGrid.Children.Add(cell);
            }
        }

        void RenderCalendar()
        {
            if (_calCells[0] == null) return;
            CalTitle.Text = Tr.TextInfo.ToTitleCase(_calMonth.ToString("MMMM yyyy", Tr));
            var gridStart = _calMonth.AddDays(-(((int)_calMonth.DayOfWeek + 6) % 7));

            var busy = new HashSet<DateTime>();
            foreach (var ev in _cal.Between(gridStart, gridStart.AddDays(42)))
            {
                var endDay = ev.End > ev.Start ? ev.End.AddTicks(-1).Date : ev.Start.Date;
                for (var d = ev.Start.Date; d <= endDay && d < gridStart.AddDays(42); d = d.AddDays(1)) busy.Add(d);
            }

            for (int i = 0; i < 42; i++)
            {
                var d = gridStart.AddDays(i);
                var cell = _calCells[i];
                cell.Tag = d;
                _calNums[i].Text = d.Day.ToString();
                bool today = d == DateTime.Today, sel = d == _calSelected, other = d.Month != _calMonth.Month;
                _calNums[i].FontWeight = today ? FontWeights.Bold : FontWeights.Normal;
                _calNums[i].SetResourceReference(TextBlock.ForegroundProperty, today && !sel ? "Accent" : (sel ? "OnAccent" : "Fg"));
                _calNums[i].Opacity = other ? 0.35 : 1;
                if (sel) cell.SetResourceReference(Border.BackgroundProperty, "Accent");
                else cell.Background = Brushes.Transparent;
                _calDots[i].Visibility = busy.Contains(d) ? Visibility.Visible : Visibility.Hidden;
                if (sel) _calDots[i].SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "OnAccent");
                else _calDots[i].SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
            }

            DayTitle.Text = _calSelected == DateTime.Today ? "Bugün"
                : _calSelected == DateTime.Today.AddDays(1) ? "Yarın"
                : _calSelected.ToString("d MMMM dddd", Tr);
            var list = _cal.On(_calSelected);
            DayEvents.ItemsSource = list;
            NoEvents.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            NoEvents.Text = _settings.CalendarUrls.Count == 0 ? "Takvim bağlı değil\nAyarlar'dan bağla" : "Etkinlik yok";
        }

        void Cal_Prev(object s, RoutedEventArgs e) { _calMonth = _calMonth.AddMonths(-1); RenderCalendar(); }
        void Cal_Next(object s, RoutedEventArgs e) { _calMonth = _calMonth.AddMonths(1); RenderCalendar(); }
        void Cal_Today(object s, MouseButtonEventArgs e)
        {
            _calSelected = DateTime.Today;
            _calMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            RenderCalendar();
        }
        void Cal_OpenGoogle(object s, RoutedEventArgs e) => OpenPath("https://calendar.google.com/calendar/r/day/" + _calSelected.ToString("yyyy/M/d"));

        async Task SyncCalendar()
        {
            _lastCalSync = DateTime.Now;
            var msg = await _cal.SyncAsync(_settings.CalendarUrls);
            CalStatus.Text = msg;
            CalSettingsStatus.Text = msg;
            RenderCalendar();
        }

        async void Cal_Save(object s, RoutedEventArgs e)
        {
            _settings.CalendarUrls = CalUrls.Text.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            _settings.Save();
            CalSettingsStatus.Text = "Senkronlanıyor...";
            await SyncCalendar();
        }

        void Cal_Help(object s, RoutedEventArgs e)
        {
            MessageBox.Show(
                "1) Bilgisayarda calendar.google.com'u aç (telefondan olmuyor).\n" +
                "2) Sol tarafta 'Takvimlerim' altında takvimin yanındaki ⋮ > 'Ayarlar ve paylaşım'.\n" +
                "3) En alta in: 'Takvimi entegre et' > 'iCal biçimindeki gizli adres' > kopyala.\n" +
                "4) Buraya yapıştır, 'Kaydet ve senkronla'.\n\n" +
                "Samsung Takvim: etkinliklerin Google hesabına kaydedilmesi gerekir (telefonda takvim olarak " +
                "Google hesabını seç). Sadece 'Telefon / Samsung' takvimindekiler gelmez.\n\n" +
                "Not: Bu adres gizlidir, kimseyle paylaşma. Takvim 15 dk'da bir yenilenir; " +
                "Google'ın bu adresi güncellemesi birkaç saat gecikebilir.",
                "Google Takvim nasıl bağlanır?");
        }

        // ---------- Menü ----------
        void Menu_Settings(object s, RoutedEventArgs e) { TabSettings.IsChecked = true; Expand(); _collapse.Start(); }
        void Startup_Click(object s, RoutedEventArgs e) => Startup.Set(StartupCheck.IsChecked == true);
        void Menu_DataFolder(object s, RoutedEventArgs e) => OpenPath(Settings.Dir);
        void Menu_Exit(object s, RoutedEventArgs e) => Application.Current.Shutdown();
    }

    static class VolKeys
    {
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        public static void Press(byte vk)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 2, UIntPtr.Zero);
        }
    }

    static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool IsEnabled()
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue("Tessa") != null;
        }
        public static void Set(bool on)
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key, true);
            if (k == null) return;
            if (on) k.SetValue("Tessa", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("Tessa", false);
        }
    }
}
