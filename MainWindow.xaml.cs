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
using Windows.Devices.Radios;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;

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
        readonly Stack<List<(int Idx, string Path)>> _undo = new Stack<List<(int Idx, string Path)>>();
        class DevCard { public string Token; public TextBlock StatusTb; public CheckBox Auto; public Border Root; public TextBlock Hint; public StackPanel Tx; public TextBlock TxName, TxInfo; public Border TxFill; public ScaleTransform TxScale; public Button TxClose; }
        readonly HashSet<string> _sel = new HashSet<string>();
        readonly List<DevCard> _cards = new List<DevCard>();
        string _cardsKey = "";
        bool _keepSel;
        // yükleniyor simgesi
        int _preparing; bool _spinning; DateTime _doneUntil;
        // sağ panel
        bool _dayOpen;
        int _sysTick;
        readonly DispatcherTimer _brightTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        bool _brightLoading;
        ContextMenu _outMenu;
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
            DevCol.Width = new GridLength(Math.Max(110, _settings.DevColWidth));
            ApplyShelfView();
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
            _brightTimer.Tick += (s, e) =>
            {
                _brightTimer.Stop();
                int v = (int)Math.Round(BrightSlider.Value);
                Task.Run(() => WriteBrightness(v));
            };

            _media.Changed += UpdateMedia;

            Loaded += async (s, e) =>
            {
                Reposition();
                OnTick();
                if (_settings.NeedsWizard) OpenWizard();
                else Announce("Tessa açıldı");
                try { await _media.InitAsync(); } catch { }
            };
            SourceInitialized += (s, e) => { HideFromAltTab(); RegisterHotkey(); SetupGuard(); };
            SystemEvents.DisplaySettingsChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Reposition));
        }

        // ---------- Pencere ----------
        void Reposition()
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2 + (DevMode.On ? DevMode.OffsetX : 0);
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
            CancelAnnounce();
            _expanded = true;
            DevMode.Log("expand");
            if (_fsHidden) GuardTick(); // tam ekranda gizliyse görünür olsun
            Animate(EW, EH, 420, new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut });
            Island.CornerRadius = new CornerRadius(0, 0, 28, 28);
            Fade(Compact, 0, 120, () => { if (_expanded) Compact.Visibility = Visibility.Collapsed; });
            Expanded.Visibility = Visibility.Visible;
            Fade(Expanded, 1, 260, null, 90);
            SyncVolume();
            RefreshSystem();
            _ = LoadBrightnessAsync();
        }

        void Collapse()
        {
            if (!_expanded) return;
            _expanded = false;
            DevMode.Log("collapse");
            ShowDay(false); // sonraki açılışta yine sistem paneli görünsün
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
            bool menuOpen = IslandMenu.IsOpen || ShelfMenu.IsOpen || (_outMenu != null && _outMenu.IsOpen);
            bool typing = Keyboard.FocusedElement is TextBox tb && tb.IsKeyboardFocusWithin && IsActive;
            if (Island.IsMouseOver || CursorOverIsland() || menuOpen || _dragOver || _draggingOut || typing || _ask != null || _confirming || DateTime.Now < _notifyUntil || WizOpen) return;
            _collapse.Stop();
            Collapse();
        }

        void Island_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_fs && !_expanded) return; // tam ekranda hemen açılmaz: küçük adanın üstünde bekleyince (PeekTick)
            Expand();
        }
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

            // Medya modu: medya oturumu "Playing" ya da ses var; kısa sessizlikte titremesin diye 1,5 sn tutulur.
            // Solda durum (sayaç/aktarım) görünürken saat oraya sığmaz: o sırada eski düzen.
            var now = DateTime.Now;
            if (active || _media.IsPlaying) _lastPlay = now;
            bool statusShown = Spin.Visibility == Visibility.Visible || DoneIcon.Visibility == Visibility.Visible
                               || !string.IsNullOrEmpty(CompactStatus.Text);
            SetMediaMode(!statusShown && (now - _lastPlay).TotalMilliseconds < MediaHoldMs);

            if (!active && !_mediaMode && Bars.Visibility != Visibility.Visible)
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
            if (!active && allLow && !_mediaMode && now > _barsFadeUntil)
            {
                Bars.Visibility = Visibility.Hidden;
                Bars.BeginAnimation(OpacityProperty, null);
                Bars.Opacity = 1;
                BarsShift.BeginAnimation(TranslateTransform.XProperty, null);
                BarsShift.X = 0;
            }
        }

        // ---------- Medya modu (kapalı ada) ----------
        const int MediaHoldMs = 1500, ShiftMs = 200;
        const double ClockDim = 0.7;
        bool _mediaMode;
        DateTime _lastPlay = DateTime.MinValue, _barsFadeUntil = DateTime.MinValue, _shiftUntil = DateTime.MinValue;

        // Saat: ortadan sol kenara; çubuklar: sağ kenardan ortaya (ikisi de Compact gridinin tüm genişliğinde)
        double ClockLeftX() => -(Compact.ActualWidth - CompactClock.ActualWidth) / 2;
        double BarsCenterX() => -(Compact.ActualWidth - Bars.ActualWidth) / 2;

        void SetMediaMode(bool on)
        {
            if (Compact.ActualWidth <= 0) return; // henüz yerleşim yok
            if (on == _mediaMode)
            {
                // Saat metni dakikada bir değişir, genişliği oynayabilir: animasyon yoksa sol kenara yeniden hizala
                if (on && DateTime.Now > _shiftUntil)
                {
                    ClockShift.BeginAnimation(TranslateTransform.XProperty, null);
                    ClockShift.X = ClockLeftX();
                }
                return;
            }
            _mediaMode = on;
            _shiftUntil = DateTime.Now.AddMilliseconds(ShiftMs + 50);
            var d = TimeSpan.FromMilliseconds(ShiftMs);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation A(double to) => new DoubleAnimation(to, d) { EasingFunction = ease };

            ClockShift.BeginAnimation(TranslateTransform.XProperty, A(on ? ClockLeftX() : 0));
            CompactClock.BeginAnimation(OpacityProperty, A(on ? ClockDim : 1));

            if (on)
            {
                if (Bars.Visibility != Visibility.Visible)
                {
                    // Çubuklar ortada belirsin (sağdan kaymadan)
                    BarsShift.BeginAnimation(TranslateTransform.XProperty, null);
                    BarsShift.X = BarsCenterX();
                    Bars.Opacity = 0;
                    Bars.Visibility = Visibility.Visible;
                }
                else BarsShift.BeginAnimation(TranslateTransform.XProperty, A(BarsCenterX()));
                Bars.BeginAnimation(OpacityProperty, A(1));
            }
            else
            {
                bool sound = _meter.Peak() > 0.004f;
                if (sound)
                {
                    // Ses sürüyor ama durum göründü: çubuklar eski yerine (sağa) kayar
                    BarsShift.BeginAnimation(TranslateTransform.XProperty, A(0));
                }
                else
                {
                    // Medya durdu: çubuklar ortada sönsün, sonra sağdaki yerine sıfırlansın
                    _barsFadeUntil = DateTime.Now.AddMilliseconds(ShiftMs + 30);
                    var fade = A(0);
                    fade.Completed += (s, e) =>
                    {
                        if (_mediaMode) return;
                        Bars.Visibility = Visibility.Hidden;
                        Bars.BeginAnimation(OpacityProperty, null);
                        Bars.Opacity = 1;
                        BarsShift.BeginAnimation(TranslateTransform.XProperty, null);
                        BarsShift.X = 0;
                    };
                    Bars.BeginAnimation(OpacityProperty, fade);
                }
            }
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
            if (_expanded) { SyncVolume(); RefreshBridgeUi(); RefreshSystem(); }
            if (WizOpen) WizTick();
            UpdateBusy();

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
                    if (_fsHidden) _timerMissed = true; // tam ekranda ada açılmaz, çıkınca özet
                    else { Expand(); _collapse.Start(); }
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

            // Kompakt görünümde yer dar: yalnızca kısa mesajlar yazı olarak gösterilir (gönderme durumu simgeyle)
            if (_flash != null && now < _flashUntil && _flash.Length <= 8) status = _flash;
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

        void ShelfMenu_Opened(object sender, RoutedEventArgs e)
        {
            SendMenu.Items.Clear();
            var devs = _bridge.Snapshot();
            if (devs.Count == 0)
            {
                SendMenu.Items.Add(new MenuItem { Header = "Eşleşmiş cihaz yok", IsEnabled = false });
                return;
            }
            foreach (var d in devs)
            {
                var mi = new MenuItem { Header = d.Name + (d.Online ? "" : " (çevrimdışı)"), Tag = d.Token };
                mi.Click += ShelfSendTo;
                SendMenu.Items.Add(mi);
            }
            if (devs.Count > 1)
            {
                var all = new MenuItem { Header = "Tümüne", Tag = "*" };
                all.Click += ShelfSendTo;
                SendMenu.Items.Add(all);
            }
        }

        async void ShelfSendTo(object sender, RoutedEventArgs e)
        {
            var tag = (sender as MenuItem)?.Tag as string;
            var paths = SelectedItems.Select(x => x.Path).ToList();
            if (tag == null || paths.Count == 0) return;
            await SendToTablet(paths, tag == "*" ? null : new[] { tag });
        }

        void Shelf_Open(object s, RoutedEventArgs e) { if (Selected != null) OpenPath(Selected.Path); }

        void Shelf_ShowInFolder(object s, RoutedEventArgs e)
        {
            if (Selected == null) return;
            Process.Start("explorer.exe", $"/select,\"{Selected.Path}\"");
        }

        List<ShelfItem> SelectedItems => ShelfList.SelectedItems.Cast<ShelfItem>().ToList();

        /// <summary>Seçili öğeleri raftan kaldırır (dosyalar diskten silinmez). Ctrl+Z ile geri alınır.</summary>
        void RemoveSelected()
        {
            var sel = SelectedItems;
            if (sel.Count == 0) return;
            var rec = sel.Select(x => (_shelf.IndexOf(x), x.Path)).OrderBy(t => t.Item1).ToList();
            foreach (var x in sel) _shelf.Remove(x);
            _undo.Push(rec);
            SaveShelf();
            Flash($"{sel.Count} öğe raftan kaldırıldı (Ctrl+Z: geri al)", 3);
        }

        void UndoRemove()
        {
            if (_undo.Count == 0) { Flash("Geri alınacak bir şey yok", 2); return; }
            var rec = _undo.Pop();
            ShelfList.SelectedItems.Clear();
            int n = 0;
            foreach (var (idx, path) in rec)
            {
                if (!File.Exists(path) && !Directory.Exists(path)) continue; // dosya bu arada silinmiş
                if (_shelf.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                var it = new ShelfItem(path);
                _shelf.Insert(Math.Min(idx, _shelf.Count), it);
                ShelfList.SelectedItems.Add(it);
                n++;
            }
            SaveShelf();
            Flash($"{n} öğe geri geldi", 2);
        }

        void Shelf_Remove(object s, RoutedEventArgs e) => RemoveSelected();

        void Shelf_Clear(object s, RoutedEventArgs e)
        {
            ShelfList.SelectAll();
            RemoveSelected();
        }

        // Raftan dışarı sürükleme (masaüstüne, Discord'a, tarayıcıya...)
        void Shelf_PreviewDown(object sender, MouseButtonEventArgs e)
        {
            _dragStart = e.GetPosition(null);
            _dragItem = (e.OriginalSource as FrameworkElement)?.DataContext as ShelfItem;
            _keepSel = false;
            // Birden çok öğe seçiliyken seçili birine basınca seçim bozulmasın (hepsini birlikte sürükle)
            if (_dragItem != null && ShelfList.SelectedItems.Count > 1 && ShelfList.SelectedItems.Contains(_dragItem)
                && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0)
            {
                _keepSel = true;
                e.Handled = true;
            }
        }

        void Shelf_PreviewUp(object sender, MouseButtonEventArgs e)
        {
            // Sürükleme olmadan bırakıldıysa seçimi tek öğeye indir
            if (_keepSel && _dragItem != null)
            {
                var it = _dragItem;
                ShelfList.SelectedItems.Clear();
                ShelfList.SelectedItems.Add(it);
            }
            _keepSel = false;
        }

        void Shelf_PreviewRightDown(object sender, MouseButtonEventArgs e)
        {
            var it = (e.OriginalSource as FrameworkElement)?.DataContext as ShelfItem;
            if (it != null && ShelfList.SelectedItems.Count > 1 && ShelfList.SelectedItems.Contains(it)) e.Handled = true;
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
                var paths = ShelfList.SelectedItems.Contains(_dragItem)
                    ? ShelfList.SelectedItems.Cast<ShelfItem>().Select(x => x.Path).ToArray()
                    : new[] { _dragItem.Path };
                var data = new DataObject(DataFormats.FileDrop, paths);
                DragDrop.DoDragDrop(ShelfList, data, DragDropEffects.Copy);
            }
            finally
            {
                _draggingOut = false;
                _keepSel = false;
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


        void SetupBridge()
        {
            _bridge.Received += path => Dispatcher.BeginInvoke(new Action(() => OnReceivedFromTablet(path)));
            _bridge.Paired += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                _cardsKey = "";
                RefreshBridgeUi();
                TabletStatus.Text = "Yeni cihaz eşleşti";
                Flash("Yeni cihaz eşleşti", 5);
                WizOnPaired();
            }));
            _bridge.PdfFailed += (name, why) => Dispatcher.BeginInvoke(new Action(() =>
                NotifyPdfFailed("PDF'e çevrilemedi, orijinal olarak kaydedildi: " + name)));
            _bridge.InboxFallback += bad => Dispatcher.BeginInvoke(new Action(() =>
                Tray.Current?.Notify("Gelen klasörüne ulaşılamadı (" + bad + "). Dosyalar Belgeler\\Tessa klasörüne kaydediliyor.")));
            // Sihirbaz görecek yeni kullanıcıda sunucu Firewall adımına kadar bekler (Windows'un kendi izin penceresi
            // sihirbazın üstüne çıkmasın). Diğer herkeste hemen başlar.
            if (!_settings.NeedsWizard) StartBridge();
            else RefreshBridgeUi();

            _clipDebounce.Tick += (s, e) => { _clipDebounce.Stop(); AutoSendClipboard(); };
        }

        bool _bridgeStarted;
        string _bridgeErr;

        /// <summary>Sunucuyu bir kez başlatır (sonraki çağrılar bir şey yapmaz).</summary>
        void StartBridge()
        {
            if (_bridgeStarted) return;
            _bridgeStarted = true;
            _bridgeErr = _bridge.Start();
            RefreshBridgeUi();
            if (_bridgeErr != null) SyncStatus.Text = _bridgeErr;
        }

        string _tabletKey;

        /// <summary>Her eşleşmiş cihaz için ad + durum satırı; sadece bir şey değişince yeniden çizer.</summary>
        void RenderTabletDevices(List<BridgeServer.DeviceInfo> snap)
        {
            var key = string.Join("|", snap.Select(d => $"{d.Token}:{d.Name}:{d.Online}:{d.Pending}"));
            if (key == _tabletKey) return;
            _tabletKey = key;
            TabletDevices.Children.Clear();
            foreach (var d in snap)
            {
                var box = new StackPanel { Margin = new Thickness(0, 4, 0, 2) };
                box.Children.Add(new TextBlock { Text = d.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                var st = new TextBlock
                {
                    Text = (d.Online ? "Bağlı" : "Bekleniyor (kapalı ya da ağda değil)") + (d.Pending > 0 ? $" · {d.Pending} dosya sırada" : ""),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                };
                st.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                box.Children.Add(st);
                TabletDevices.Children.Add(box);
            }
        }

        /// <summary>Parmak izi kısa gösterilir; tıklayınca 64 karakterlik tamamı panoya kopyalanır.</summary>
        void Fp_Click(object s, MouseButtonEventArgs e)
        {
            try { Clipboard.SetText(_bridge.Fingerprint); Flash("Parmak izi kopyalandı"); }
            catch { Flash("Kopyalanamadı"); }
        }

        /// <summary>Ayarlar kartlarında fare tekeri her yerde (takvim adres kutusunun üstünde de) kartı kaydırır.</summary>
        void SettingsScroll_Wheel(object s, MouseWheelEventArgs e)
        {
            var sv = (ScrollViewer)s;
            if (sv.ScrollableHeight <= 0) return;
            sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta / 3.0);
            e.Handled = true;
        }

        void RefreshBridgeUi()
        {
            var snap = _bridge.Snapshot();
            bool paired = snap.Count > 0;
            // Ayarlar > Genel > Tablet: cihazlar alt alta, sonra kod / PC adresi / parmak izi
            RenderTabletDevices(snap);
            string st = (paired ? "Yeni cihaz kodu: " : "Eşleşme kodu: ") + _bridge.PairCode
                + "\nPC: " + BridgeServer.LocalIps();
            if (SyncStatus.Text != st) SyncStatus.Text = st;
            var fp = string.IsNullOrEmpty(_bridge.FingerprintShort) ? "" : "Güvenlik parmak izi: " + _bridge.FingerprintShort + "  (kopyala)";
            if (FpText.Text != fp) FpText.Text = fp;
            FpText.Visibility = fp.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            // Raf sekmesindeki cihaz kartları
            var key = string.Join("|", snap.Select(d => d.Token + ":" + d.Name));
            if (key != _cardsKey) { _cardsKey = key; RebuildDeviceCards(snap); }
            foreach (var c in _cards)
            {
                var d = snap.FirstOrDefault(x => x.Token == c.Token);
                if (d == null) continue;
                var s2 = d.Online ? "Bağlı" : "Bekleniyor";
                if (d.Pending > 0) s2 += $" · {d.Pending} sırada";
                if (d.PdfBusy > 0 || PdfPreparingFor(d.Token)) s2 = "PDF hazırlanıyor";
                if (c.StatusTb.Text != s2) c.StatusTb.Text = s2;
                if (c.Auto.IsChecked != d.AutoSend) c.Auto.IsChecked = d.AutoSend;
                UpdateXferUi(c, d);
            }
        }

        static string FmtSize(double b)
        {
            if (b >= 1073741824) return (b / 1073741824).ToString("0.0") + " GB";
            return (b / 1048576).ToString("0") + " MB";
        }

        static string FmtTime(double sec)
        {
            if (double.IsNaN(sec) || double.IsInfinity(sec) || sec < 0) return "";
            int s = (int)Math.Ceiling(sec);
            if (s < 60) return s + " sn";
            if (s < 3600) return (s / 60) + " dk " + (s % 60) + " sn";
            return (s / 3600) + " sa " + ((s % 3600) / 60) + " dk";
        }

        void UpdateXferUi(DevCard c, BridgeServer.DeviceInfo d)
        {
            bool has = d.XState != 0;
            c.Tx.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            c.Hint.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            if (!has) return;
            double frac = d.XTotal > 0 ? Math.Min(1.0, (double)d.XDone / d.XTotal) : 0;
            c.TxScale.ScaleX = d.XState == 2 ? 1 : frac;
            c.TxName.Text = d.XName;
            c.TxClose.Visibility = d.XState == 1 ? Visibility.Collapsed : Visibility.Visible;
            string info;
            if (d.XState == 2) info = d.XUp ? "Alındı" : "Gönderim tamamlandı";
            else if (d.XState == 3) info = string.IsNullOrEmpty(d.XMsg) ? "Kesildi" : d.XMsg;
            else
            {
                double secs = (DateTime.UtcNow.Ticks - d.XStarted) / (double)TimeSpan.TicksPerSecond;
                double speed = secs > 0.5 ? d.XDone / secs : 0;
                info = (d.XUp ? "Alınıyor " : "Gönderiliyor ") + (int)(frac * 100) + "%\n" + FmtSize(d.XDone) + " / " + FmtSize(d.XTotal);
                if (speed > 1) info += "\n" + (speed / 1048576).ToString("0.0") + " MB/sn · " + FmtTime((d.XTotal - d.XDone) / speed);
            }
            if (c.TxInfo.Text != info) c.TxInfo.Text = info;
        }

        void RebuildDeviceCards(List<BridgeServer.DeviceInfo> list)
        {
            DevicePanel.Children.Clear();
            _cards.Clear();
            NoDeviceHint.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var icons = (FontFamily)FindResource("Icons");

            foreach (var d in list)
            {
                var tok = d.Token;
                var root = new Border
                {
                    CornerRadius = new CornerRadius(16),
                    BorderThickness = new Thickness(1.5),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 8, 8),
                    AllowDrop = true,
                };
                root.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                root.SetResourceReference(Border.BorderBrushProperty, "AccentStrong");
                root.DragEnter += (s, e) => root.SetResourceReference(Border.BackgroundProperty, "AccentStrong");
                root.DragLeave += (s, e) => UpdateSelUi();
                root.MouseLeftButtonUp += (s, e) =>
                {
                    if (_sel.Contains(tok)) _sel.Remove(tok); else _sel.Add(tok);
                    UpdateSelUi();
                };
                root.DragOver += Island_DragOver;
                root.Drop += async (s, e) =>
                {
                    e.Handled = true; // rafa eklenmesin
                    _dragOver = false;
                    UpdateSelUi();
                    if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                        await SendToTablet(files, new[] { tok });
                };

                var pd = _settings.Devices.FirstOrDefault(z => z.Token == tok);
                root.Width = Math.Clamp(pd?.W ?? 150, 100, 420);
                root.Height = Math.Clamp(pd?.H ?? 170, 90, 420);

                var content = new Grid();
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var head = new DockPanel();
                var edit = new Button { Content = "\uE70F", FontFamily = icons, FontSize = 11, Margin = new Thickness(4, 0, 0, 0), ToolTip = "Adı değiştir" };
                edit.SetResourceReference(FrameworkElement.StyleProperty, "PillBtn");
                edit.FontFamily = icons;
                edit.Click += (s, e) => RenameDevice(tok);
                DockPanel.SetDock(edit, Dock.Right);
                head.Children.Add(edit);
                head.Children.Add(new TextBlock
                {
                    Text = d.Name,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                content.Children.Add(head);

                var status = new TextBlock { FontSize = 10, Margin = new Thickness(0, 2, 0, 0), Text = d.Online ? "Bağlı" : "Bekleniyor" };
                status.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                Grid.SetRow(status, 1);
                content.Children.Add(status);

                // Bırakma alanı: kartın boş kalan tüm yerini doldurur
                var zone = new Grid { Margin = new Thickness(0, 6, 0, 6) };
                var rect = new System.Windows.Shapes.Rectangle
                {
                    RadiusX = 10,
                    RadiusY = 10,
                    StrokeThickness = 1.2,
                    StrokeDashArray = new DoubleCollection { 3, 3 },
                    Fill = Brushes.Transparent,
                };
                rect.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentStrong");
                zone.Children.Add(rect);
                var hint = new TextBlock
                {
                    Text = "Dosyayı\nburaya bırak",
                    FontSize = 10,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                zone.Children.Add(hint);

                // Büyük dosya aktarımı: ilerleme çubuğu (100 MB altında hiç görünmez)
                var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 4, 8, 4), Visibility = Visibility.Collapsed };
                var txTitle = new DockPanel();
                var txClose = new Button { Content = "\uE711", FontFamily = icons, FontSize = 9, Width = 20, Height = 20, ToolTip = "Kapat", Visibility = Visibility.Collapsed, Margin = new Thickness(4, 0, 0, 0) };
                txClose.SetResourceReference(FrameworkElement.StyleProperty, "IconBtn");
                txClose.Margin = new Thickness(4, 0, 0, 0);
                txClose.Click += (s, e) => { _bridge.ClearXfer(tok); RefreshBridgeUi(); };
                DockPanel.SetDock(txClose, Dock.Right);
                var txName = new TextBlock { FontSize = 10, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                txTitle.Children.Add(txClose);
                txTitle.Children.Add(txName);
                tx.Children.Add(txTitle);
                var txBar = new Grid { Height = 6, Margin = new Thickness(0, 5, 0, 4) };
                var txTrack = new Border { CornerRadius = new CornerRadius(3) };
                txTrack.SetResourceReference(Border.BackgroundProperty, "BtnHover");
                var txScale = new ScaleTransform(0, 1);
                var txFill = new Border { CornerRadius = new CornerRadius(3), RenderTransformOrigin = new Point(0, 0.5), RenderTransform = txScale };
                txFill.SetResourceReference(Border.BackgroundProperty, "Accent");
                txBar.Children.Add(txTrack);
                txBar.Children.Add(txFill);
                tx.Children.Add(txBar);
                var txInfo = new TextBlock { FontSize = 10, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left };
                txInfo.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                tx.Children.Add(txInfo);
                zone.Children.Add(tx);
                Grid.SetRow(zone, 2);
                content.Children.Add(zone);

                var auto = new CheckBox
                {
                    Content = "Otomatik SS",
                    IsChecked = d.AutoSend,
                    ToolTip = "Açıkken Win+Shift+S ile aldığın ekran görüntüsü bu cihaza kendiliğinden gider",
                };
                auto.SetResourceReference(FrameworkElement.StyleProperty, "Toggle");
                auto.Click += (s, e) =>
                {
                    _bridge.SetAuto(tok, auto.IsChecked == true);
                    Flash(auto.IsChecked == true ? "Otomatik SS açık: " + d.Name : "Otomatik SS kapalı: " + d.Name, 3);
                };
                Grid.SetRow(auto, 3);
                content.Children.Add(auto);

                // Sağ alt köşeden sürükleyerek boyut ayarı (genişlik ve yükseklik ayrı ayrı)
                var thumb = new System.Windows.Controls.Primitives.Thumb
                {
                    Width = 18,
                    Height = 18,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, -6, -4),
                    Cursor = Cursors.SizeNWSE,
                    Background = Brushes.Transparent,
                    ToolTip = "Sürükleyerek kutunun boyutunu ayarla",
                    Template = ThumbTemplate(),
                };
                thumb.PreviewMouseLeftButtonUp += (s, e) => e.Handled = true; // boyutlandırma seçimi değiştirmesin
                var grip = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 14,5 L 5,14 M 14,10 L 10,14"),
                    StrokeThickness = 1.6,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    IsHitTestVisible = false,
                    Width = 18,
                    Height = 18,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, -6, -4),
                    Opacity = 0.7,
                };
                grip.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "SubFg");
                thumb.DragDelta += (s, e) =>
                {
                    root.Width = Math.Clamp(root.Width + e.HorizontalChange, 100, 420);
                    root.Height = Math.Clamp(root.Height + e.VerticalChange, 90, 420);
                };
                thumb.DragCompleted += (s, e) =>
                {
                    var p = _settings.Devices.FirstOrDefault(z => z.Token == tok);
                    if (p != null) { p.W = root.Width; p.H = root.Height; _settings.Save(); }
                };
                var sp = new Grid();
                sp.Children.Add(content);
                sp.Children.Add(grip);
                sp.Children.Add(thumb);

                root.Child = sp;
                DevicePanel.Children.Add(root);
                _cards.Add(new DevCard { Token = tok, StatusTb = status, Auto = auto, Root = root, Hint = hint, Tx = tx, TxName = txName, TxInfo = txInfo, TxFill = txFill, TxScale = txScale, TxClose = txClose });
            }
            _sel.RemoveWhere(t => !list.Any(d => d.Token == t));
            UpdateSelUi();
        }

        static ControlTemplate ThumbTemplate()
        {
            var f = new FrameworkElementFactory(typeof(Border));
            f.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            return new ControlTemplate(typeof(System.Windows.Controls.Primitives.Thumb)) { VisualTree = f };
        }

        /// <summary>Seçili cihaz kartlarını vurgular; Ctrl+V seçili cihazlara gider.</summary>
        void UpdateSelUi()
        {
            foreach (var cd in _cards)
            {
                bool on = _sel.Contains(cd.Token);
                cd.Root.BorderThickness = new Thickness(on ? 3 : 1.5);
                cd.Root.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "AccentStrong");
                cd.Root.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                cd.Hint.Text = on ? "Seçili\nCtrl+V buraya gider" : "Dosyayı\nburaya bırak";
            }
            RefreshDevScroll();
        }

        // ---------- Cihaz alanı: yukarı / aşağı kaydırma düğmeleri ----------
        void RefreshDevScroll()
        {
            bool over = DevScroll.ScrollableHeight > 1;
            var v = over ? Visibility.Visible : Visibility.Collapsed;
            DevUp.Visibility = v;
            DevDown.Visibility = v;
            DevUp.IsEnabled = DevScroll.VerticalOffset > 1;
            DevDown.IsEnabled = DevScroll.VerticalOffset < DevScroll.ScrollableHeight - 1;
        }

        void DevScroll_Changed(object s, ScrollChangedEventArgs e) => RefreshDevScroll();

        void DevStep(int dir)
        {
            var tops = new List<double>();
            foreach (var cd in _cards)
            {
                try { tops.Add(cd.Root.TransformToAncestor(DevicePanel).Transform(new Point(0, 0)).Y); } catch { }
            }
            tops = tops.Distinct().OrderBy(t => t).ToList();
            double cur = DevScroll.VerticalOffset;
            double target = cur;
            if (dir > 0) { var n = tops.Where(t => t > cur + 2).ToList(); target = n.Count > 0 ? n.First() : DevScroll.ScrollableHeight; }
            else { var p = tops.Where(t => t < cur - 2).ToList(); target = p.Count > 0 ? p.Last() : 0; }
            DevScroll.ScrollToVerticalOffset(target);
        }

        void DevUp_Click(object s, RoutedEventArgs e) => DevStep(-1);
        void DevDown_Click(object s, RoutedEventArgs e) => DevStep(1);


        void RenameDevice(string token)
        {
            var cur = _bridge.Snapshot().FirstOrDefault(x => x.Token == token)?.Name ?? "";
            var nn = AskText("Cihaz adı", cur);
            if (string.IsNullOrWhiteSpace(nn)) return;
            _bridge.Rename(token, nn);
            _cardsKey = "";
            RefreshBridgeUi();
        }

        static string AskText(string title, string initial)
        {
            var tb = new TextBox { Text = initial, MinWidth = 240, Margin = new Thickness(0, 0, 0, 12) };
            var ok = new Button { Content = "Kaydet", IsDefault = true, Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Right };
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(tb);
            sp.Children.Add(ok);
            var w = new Window
            {
                Title = title,
                Content = sp,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                Topmost = true,
                ShowInTaskbar = false,
            };
            string result = null;
            ok.Click += (s, e) => { result = tb.Text; w.DialogResult = true; };
            w.Loaded += (s, e) => { tb.Focus(); tb.SelectAll(); };
            return w.ShowDialog() == true ? result : null;
        }

        void OnReceivedFromTablet(string f)
        {
            AddToShelf(f);
            TabletStatus.Text = "Tabletten geldi: " + Path.GetFileName(f);
            if (_fsHidden) { _missedFiles++; return; } // tam ekranda sessiz: dosya kaydedildi, çıkınca özet
            Flash("Tabletten geldi", 5);
            SystemSounds.Asterisk.Play();
            TabShelf.IsChecked = true;
            _notifyUntil = DateTime.Now.AddSeconds(4);
            Expand();
            _collapse.Start();
        }

        static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".heic" };

        /// <summary>Dosyaları köprü kuyruğuna koyar; tablet bağlıysa anında iner, değilse bağlanınca.</summary>
        async Task SendToTablet(IEnumerable<string> files, IEnumerable<string> tokens = null)
        {
            var list = files.Where(File.Exists).ToList();
            if (list.Count == 0) { TabletStatus.Text = "Klasör gönderilemez, dosya seç"; return; }
            if (!_bridge.IsPaired) { TabletStatus.Text = "Önce bir cihaz eşleştir (Ayarlar)"; return; }
            var tk = tokens?.ToList();

            // Office dosyası varsa bir kez sor; diğer dosyalar (PDF, video, resim...) sormadan gider
            int office = list.Count(OfficePdf.IsOffice);
            bool asPdf = office > 0 && await AskPdfAsync(office);

            int ok = 0;
            var failed = new List<string>();
            _preparing++;
            UpdateBusy();
            try
            {
                foreach (var f in list)
                {
                    if (asPdf && OfficePdf.IsOffice(f))
                    {
                        TabletStatus.Text = "PDF hazırlanıyor: " + Path.GetFileName(f);
                        if (await SendAsPdf(f, tk)) { ok++; continue; }
                        failed.Add(Path.GetFileName(f)); // çevrilemedi: aşağıda orijinali gider
                    }
                    TabletStatus.Text = "Hazırlanıyor: " + Path.GetFileName(f);
                    try { await Task.Run(() => _bridge.Enqueue(f, tk)); ok++; }
                    catch (Exception ex) { TabletStatus.Text = "Hata: " + ex.Message; }
                }
            }
            finally
            {
                _preparing--;
                UpdateBusy();
            }
            TabletStatus.Text = $"{ok} dosya gönderiliyor";
            if (failed.Count > 0)
                NotifyPdfFailed("PDF'e çevrilemedi, orijinal olarak gönderildi: " + string.Join(", ", failed));
        }

        // ---------- Office -> PDF ----------
        readonly Dictionary<string, int> _pdfPrep = new Dictionary<string, int>(); // cihaz token'ı ("*" = hepsi) -> hazırlanan PDF sayısı
        readonly SemaphoreSlim _askLock = new SemaphoreSlim(1, 1);
        TaskCompletionSource<bool> _ask;
        const int AskSeconds = 15;

        /// <summary>Dosyayı temp klasörde PDF'e çevirip kuyruğa koyar. Başarısızsa false (çağıran orijinali gönderir).</summary>
        async Task<bool> SendAsPdf(string f, List<string> tk)
        {
            var work = Path.Combine(Path.GetTempPath(), "Tessa-pdf-" + Guid.NewGuid().ToString("N"));
            var keys = tk == null ? new List<string> { "*" } : tk;
            foreach (var k in keys) _pdfPrep[k] = _pdfPrep.GetValueOrDefault(k) + 1;
            RefreshBridgeUi();
            try
            {
                Directory.CreateDirectory(work);
                var pdf = await OfficePdf.ConvertAsync(f, work);
                await Task.Run(() => _bridge.Enqueue(pdf, tk)); // kuyruğa kopyalanır, temp silinebilir
                return true;
            }
            catch { return false; }
            finally
            {
                foreach (var k in keys) { if (--_pdfPrep[k] <= 0) _pdfPrep.Remove(k); }
                try { Directory.Delete(work, true); } catch { }
                RefreshBridgeUi();
            }
        }

        bool PdfPreparingFor(string token) => _pdfPrep.ContainsKey(token) || _pdfPrep.ContainsKey("*");

        /// <summary>Adada "PDF mi, orijinal mi?" sorusu. true = PDF. 15 sn cevap yoksa orijinal (false).</summary>
        async Task<bool> AskPdfAsync(int count)
        {
            await _askLock.WaitAsync();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            try
            {
                ShowIfHidden();
                Expand();
                _ask = new TaskCompletionSource<bool>();
                int left = AskSeconds;
                AskPdfText.Text = (count == 1 ? "Office dosyası" : count + " Office dosyası") + ": PDF olarak mı, orijinal olarak mı gönderilsin?";
                AskOrigBtn.Content = $"Orijinal ({left})";
                AskBar.Visibility = Visibility.Visible;
                timer.Tick += (s, e) =>
                {
                    left--;
                    if (left <= 0) _ask?.TrySetResult(false);
                    else AskOrigBtn.Content = $"Orijinal ({left})";
                };
                timer.Start();
                return await _ask.Task;
            }
            finally
            {
                timer.Stop();
                _ask = null;
                AskBar.Visibility = Visibility.Collapsed;
                _collapse.Start();
                _askLock.Release();
            }
        }

        void Ask_Pdf(object s, RoutedEventArgs e) => _ask?.TrySetResult(true);
        void Ask_Orig(object s, RoutedEventArgs e) => _ask?.TrySetResult(false);

        /// <summary>PDF hatası: Windows bildirimi + adada kısa mesaj. Dosya her durumda orijinal haliyle gider/kalır.</summary>
        void NotifyPdfFailed(string msg)
        {
            TabletStatus.Text = msg;
            Flash("PDF hata", 5);
            Tray.Current?.Notify(msg);
        }

        void SendImage(byte[] png, IEnumerable<string> tokens = null)
        {
            if (!_bridge.IsPaired) { Flash("Önce bir cihaz eşleştir", 5); return; }
            var name = $"Tessa_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            var tk = tokens?.ToList();
            _preparing++;
            UpdateBusy();
            _ = Task.Run(() => _bridge.EnqueueBytes(name, png, tk))
                .ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => { _preparing--; UpdateBusy(); })));
            _lastSentHash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(png));
            _lastSentAt = DateTime.Now;
            TabletStatus.Text = "Görsel gönderiliyor";
        }

        /// <summary>Kısayol hedefi: "Otomatik SS" açık cihazlar; hiçbiri açık değilse hepsi (null).</summary>
        string[] HotkeyTargets()
        {
            var snap = _bridge.Snapshot();
            // Kartına tıklayıp seçtiğin cihazlar önceliklidir
            var chosen = snap.Where(d => _sel.Contains(d.Token)).Select(d => d.Token).ToArray();
            if (chosen.Length > 0) return chosen;
            var on = snap.Where(d => d.AutoSend).Select(d => d.Token).ToArray();
            return on.Length > 0 ? on : null;
        }

        /// <summary>Panodaki dosya(lar) ya da görüntüyü tablete yollar. Ctrl+V (panel odaktayken) ve Ctrl+Alt+V (her yerde).</summary>
        void PasteToTablet(IEnumerable<string> tokens = null)
        {
            var tk = tokens ?? HotkeyTargets();
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    var l = Clipboard.GetFileDropList().Cast<string>().ToList();
                    _ = SendToTablet(l, tk);
                    return;
                }
            }
            catch { }
            var png = ClipboardPng();
            if (png != null) { SendImage(png, tk); return; }
            Flash("Panoda gönderilecek görsel/dosya yok", 3);
        }

        void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_expanded || Keyboard.FocusedElement is TextBox) return;
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
            bool shelf = TabShelf.IsChecked == true;

            if (e.Key == Key.V && ctrl) { e.Handled = true; PasteToTablet(); }
            else if (shelf && e.Key == Key.Delete) { e.Handled = true; RemoveSelected(); }
            else if (shelf && e.Key == Key.Z && ctrl) { e.Handled = true; UndoRemove(); }
            else if (shelf && e.Key == Key.A && ctrl) { e.Handled = true; ShelfList.SelectAll(); }
        }

        // Panoya görüntü düşünce (Win+Shift+S, kopyala...) otomatik gönder
        void AutoSendClipboard()
        {
            if (_waitingShot) return;
            // yalnızca "Otomatik SS" açık ve şu an bağlı cihazlar
            var targets = _bridge.Snapshot().Where(d => d.AutoSend && d.Online).Select(d => d.Token).ToList();
            if (targets.Count == 0) return;
            try { if (Clipboard.ContainsFileDropList()) return; } catch { return; }
            var png = ClipboardPng();
            if (png == null) return;
            var h = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(png));
            if (h == _lastSentHash && (DateTime.Now - _lastSentAt).TotalSeconds < 10) return; // aynı görüntüyü iki kez yollama
            SendImage(png, targets);
        }

        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);

        void ApplyAutoClip()
        {
            // Pano dinleyicisi olay tabanlı: boştayken CPU harcamaz. Hangi cihaza gideceğini kartlardaki anahtar belirler.
            AddClipboardFormatListener(new WindowInteropHelper(this).Handle);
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
            catch { _lastUpdCheck = DateTime.Now.AddHours(-5.5); } // internet yoksa 30 dk sonra tekrar dene (hata update.log'da)
        }

        bool _updating;

        async void Update_Click(object s, RoutedEventArgs e)
        {
            if (_updating) return; // indirme sürerken ikinci tıklama yeni indirme başlatmasın
            _updating = true;
            UpdateStatus.Visibility = Visibility.Collapsed;
            try
            {
                // Her tıklamada güncel bilgi al (eski bilgiyle yanlış sürüm indirilmesin)
                UpdateBtn.Content = "Denetleniyor...";
                var i = await Updater.LatestAsync();
                _upd = i != null && i.Build > Updater.Current ? i : null;
                if (_upd == null)
                {
                    UpdateBtn.Content = $"Güncel (v{Updater.Current})";
                    return;
                }
                UpdateBtn.Content = "İndiriliyor...";
                ShowUpdateStatus($"v{_upd.Build} indiriliyor...", false);
                var file = await Updater.DownloadAsync(_upd, (done, total, speed) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    int pct = total > 0 ? (int)(done * 100 / total) : 0;
                    UpdateBtn.Content = $"İndiriliyor %{pct}";
                    var t = $"v{_upd?.Build} indiriliyor: {done / 1048576.0:0.0} / {total / 1048576.0:0.0} MB";
                    if (speed > 1) t += $" · {speed / 1048576.0:0.00} MB/sn · ~{FmtTime((total - done) / speed)}";
                    ShowUpdateStatus(t, false);
                })));
                UpdateBtn.Content = "Yeniden başlatılıyor...";
                ShowUpdateStatus("İndirme tamam, Tessa yeniden başlıyor...", false);
                await Task.Delay(300); // yazı görünsün
                Updater.ApplyAndRestart(file);
            }
            catch (Exception ex)
            {
                UpdateBtn.Content = "Hata, tekrar dene";
                ShowUpdateStatus("Güncelleme hatası: " + ex.Message + "\nAyrıntı: " + Updater.LogPath, true);
            }
            finally { _updating = false; }
        }

        /// <summary>Ayarlar > Genel'de butonların altındaki güncelleme durumu / hata satırı.</summary>
        void ShowUpdateStatus(string text, bool error)
        {
            UpdateStatus.Text = text;
            UpdateStatus.SetResourceReference(TextBlock.ForegroundProperty, error ? "Accent" : "SubFg");
            UpdateStatus.Visibility = Visibility.Visible;
            UpdateStatus.ToolTip = error ? "Tıkla: güncelleme kaydını (update.log) aç" : null;
            UpdateStatus.Cursor = error ? Cursors.Hand : null;
        }

        void UpdateStatus_Click(object s, MouseButtonEventArgs e)
        {
            if (File.Exists(Updater.LogPath)) OpenPath(Updater.LogPath);
        }

        bool _confirming;

        void Pair_Reset(object s, RoutedEventArgs e)
        {
            bool ok;
            _confirming = true;
            try
            {
                ok = Confirm.Ask(this,
                    "Tüm eşleşmiş cihazlar silinecek, her birini yeniden eşleştirmen gerekecek. Emin misin?",
                    "Sıfırla");
            }
            finally { _confirming = false; }
            if (!ok) return;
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
            ApplyAutoClip();
            HwndSource.FromHwnd(h)?.AddHook(WndProc);
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312 && (w.ToInt32() == HotkeyId || w.ToInt32() == HotkeyPasteId)) ShowIfHidden();
            if (msg == 0x0312 && w.ToInt32() == HotkeyId) { _ = ScreenshotToTablet(); handled = true; }
            else if (msg == 0x0312 && w.ToInt32() == HotkeyPasteId) { PasteToTablet(); handled = true; }
            else if (msg == 0x031D) { _clipDebounce.Stop(); _clipDebounce.Start(); } // WM_CLIPBOARDUPDATE
            return IntPtr.Zero;
        }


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
                        SendImage(png, HotkeyTargets());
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
                    bool sameDay = _dayOpen && d == _calSelected; // açık günün üstüne tekrar basınca kapanır
                    _calSelected = d;
                    if (d.Month != _calMonth.Month || d.Year != _calMonth.Year) _calMonth = new DateTime(d.Year, d.Month, 1);
                    RenderCalendar();
                    ShowDay(!sameDay);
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

        // ---------- Sağ panel: sistem bilgisi / gün etkinlikleri ----------
        void ShowDay(bool open)
        {
            if (_dayOpen == open) return;
            _dayOpen = open;
            SysCard.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            DayCard.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open)
            {
                DayCard.Opacity = 0;
                Fade(DayCard, 1, 160, null);
            }
        }

        void Day_Close(object s, RoutedEventArgs e) => ShowDay(false);

        [StructLayout(LayoutKind.Sequential)]
        struct SysPower { public byte AC, Flag, Percent, Sys; public int Life, Full; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SysPower s);

        void RefreshSystem()
        {
            if (_dayOpen) return; // sistem kartı görünmüyorsa uğraşma
            try
            {
                if (GetSystemPowerStatus(out var p))
                {
                    string txt; double frac = 0; bool low = false;
                    if ((p.Flag & 128) != 0) txt = p.AC == 1 ? "Pil yok (fişte)" : "Pil yok";
                    else if (p.Percent == 255) txt = "Bilinmiyor";
                    else
                    {
                        bool charging = (p.Flag & 8) != 0;
                        txt = $"%{p.Percent}" + (charging ? " · Şarj oluyor" : p.AC == 1 ? " · Fişte" : " · Pilde");
                        frac = p.Percent / 100.0;
                        low = !charging && p.AC != 1 && p.Percent <= 20;
                    }
                    if (BatText.Text != txt) BatText.Text = txt;
                    BatScale.ScaleX = frac;
                    if (low) BatFill.Background = Brushes.IndianRed;
                    else BatFill.SetResourceReference(Border.BackgroundProperty, "Accent");
                }
            }
            catch { }
            if (_sysTick++ % 5 == 0)
            {
                _ = RefreshNetAsync();
                if (!BrightSlider.IsMouseCaptureWithin) _ = LoadBrightnessAsync();
            }
        }

        string _ssid = "";

        async Task RefreshNetAsync()
        {
            string wifi = "Bağlı değil", bt = "Kapalı";
            bool wifiOn = true, btOn = false;
            _ssid = "";
            try
            {
                bool found = false;
                foreach (var cp in NetworkInformation.GetConnectionProfiles())
                {
                    if (cp.IsWlanConnectionProfile && cp.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
                    {
                        wifi = cp.WlanConnectionProfileDetails.GetConnectedSsid();
                        _ssid = wifi;
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    var inet = NetworkInformation.GetInternetConnectionProfile();
                    if (inet != null && !inet.IsWlanConnectionProfile) wifi = "Kablolu bağlantı";
                }
            }
            catch { }
            try
            {
                var radios = await Radio.GetRadiosAsync();
                foreach (var r in radios)
                {
                    if (r.Kind == RadioKind.Bluetooth) { btOn = r.State == RadioState.On; bt = btOn ? "Açık" : "Kapalı"; }
                    if (r.Kind == RadioKind.WiFi && r.State == RadioState.Off) { wifiOn = false; wifi = "Kapalı"; }
                }
            }
            catch { }
            WifiText.Text = wifi;
            BtText.Text = bt;
            WifiToggle.IsChecked = wifiOn;
            BtToggle.IsChecked = btOn;
        }

        async Task SetRadioAsync(RadioKind kind, bool on)
        {
            try
            {
                var st = await Radio.RequestAccessAsync();
                if (st != RadioAccessStatus.Allowed) { Flash("İzin verilmedi", 3); await RefreshNetAsync(); return; }
                foreach (var r in await Radio.GetRadiosAsync())
                    if (r.Kind == kind) await r.SetStateAsync(on ? RadioState.On : RadioState.Off);
            }
            catch { Flash("Değiştirilemedi", 3); }
            await Task.Delay(400);
            await RefreshNetAsync();
        }

        async void WifiToggle_Click(object s, RoutedEventArgs e) => await SetRadioAsync(RadioKind.WiFi, WifiToggle.IsChecked == true);
        async void BtToggle_Click(object s, RoutedEventArgs e) => await SetRadioAsync(RadioKind.Bluetooth, BtToggle.IsChecked == true);

        ContextMenu OpenListMenu(FrameworkElement target, string loading)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = target,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Left,
                MaxHeight = 320,
            };
            menu.Items.Add(new MenuItem { Header = loading, IsEnabled = false });
            _outMenu = menu;
            menu.IsOpen = true;
            return menu;
        }

        static void OpenSettingsPage(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
        }

        async void Wifi_Click(object s, RoutedEventArgs e)
        {
            var menu = OpenListMenu(WifiBtn, "Ağlar taranıyor...");
            var items = new List<object>();
            try
            {
                if (WifiToggle.IsChecked != true) throw new InvalidOperationException("Wi-Fi kapalı");
                var acc = await WiFiAdapter.RequestAccessAsync();
                if (acc != WiFiAccessStatus.Allowed) throw new InvalidOperationException("İzin yok");
                var ads = await WiFiAdapter.FindAllAdaptersAsync();
                var ad = ads.FirstOrDefault();
                if (ad == null) throw new InvalidOperationException("Wi-Fi adaptörü yok");
                await ad.ScanAsync();
                var nets = ad.NetworkReport.AvailableNetworks
                    .Where(n => !string.IsNullOrEmpty(n.Ssid))
                    .GroupBy(n => n.Ssid)
                    .Select(g => g.OrderByDescending(n => n.SignalBars).First())
                    .OrderByDescending(n => n.SignalBars)
                    .Take(14)
                    .ToList();
                foreach (var n in nets)
                {
                    var net = n;
                    bool secure = net.SecuritySettings.NetworkAuthenticationType != NetworkAuthenticationType.Open80211;
                    var mi = new MenuItem
                    {
                        Header = net.Ssid + (secure ? "  (şifreli)" : ""),
                        IsChecked = net.Ssid == _ssid,
                    };
                    mi.Click += async (a, b) =>
                    {
                        Flash("Bağlanıyor", 3);
                        bool ok = false;
                        try
                        {
                            var r = await ad.ConnectAsync(net, WiFiReconnectionKind.Automatic);
                            ok = r.ConnectionStatus == WiFiConnectionStatus.Success;
                        }
                        catch { }
                        if (ok) Flash("Bağlandı", 3);
                        else
                        {
                            Flash("Bağlanamadı", 3);
                            if (secure) OpenSettingsPage("ms-settings:network-wifi");
                        }
                        await Task.Delay(1500);
                        await RefreshNetAsync();
                    };
                    items.Add(mi);
                }
                if (items.Count == 0) items.Add(new MenuItem { Header = "Ağ bulunamadı", IsEnabled = false });
            }
            catch (Exception ex)
            {
                items.Clear();
                items.Add(new MenuItem { Header = ex.Message, IsEnabled = false });
            }
            var all = new MenuItem { Header = "Wi-Fi ayarlarını aç" };
            all.Click += (a, b) => OpenSettingsPage("ms-settings:network-wifi");
            menu.Items.Clear();
            foreach (var it in items) menu.Items.Add(it);
            menu.Items.Add(new Separator());
            menu.Items.Add(all);
        }

        async void Bt_Click(object s, RoutedEventArgs e)
        {
            var menu = OpenListMenu(BtBtn, "Cihazlar aranıyor...");
            var items = new List<object>();
            try
            {
                if (BtToggle.IsChecked != true) throw new InvalidOperationException("Bluetooth kapalı");
                var infos = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(
                    Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromPairingState(true));
                foreach (var info in infos.OrderBy(i => i.Name))
                {
                    var id = info.Id;
                    var name = info.Name;
                    bool conn = false;
                    try
                    {
                        using var bd = await Windows.Devices.Bluetooth.BluetoothDevice.FromIdAsync(id);
                        conn = bd != null && bd.ConnectionStatus == Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected;
                    }
                    catch { }
                    var mi = new MenuItem { Header = name + (conn ? "  (bağlı)" : ""), IsChecked = conn };
                    mi.Click += async (a, b) =>
                    {
                        if (conn) { Flash("Zaten bağlı", 3); return; }
                        Flash("Bağlanıyor", 3);
                        bool ok = false;
                        try
                        {
                            using (var bd = await Windows.Devices.Bluetooth.BluetoothDevice.FromIdAsync(id))
                                if (bd != null)
                                    await bd.GetRfcommServicesAsync(Windows.Devices.Bluetooth.BluetoothCacheMode.Uncached);
                            await Task.Delay(2500);
                            using var b2 = await Windows.Devices.Bluetooth.BluetoothDevice.FromIdAsync(id);
                            ok = b2 != null && b2.ConnectionStatus == Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected;
                        }
                        catch { }
                        if (ok) Flash("Bağlandı", 3);
                        else
                        {
                            Flash("Windows'tan bağla", 4);
                            OpenSettingsPage("ms-settings:bluetooth");
                        }
                    };
                    items.Add(mi);
                }
                if (items.Count == 0) items.Add(new MenuItem { Header = "Eşleşmiş cihaz yok", IsEnabled = false });
            }
            catch (Exception ex)
            {
                items.Clear();
                items.Add(new MenuItem { Header = ex.Message, IsEnabled = false });
            }
            var all = new MenuItem { Header = "Bluetooth ayarlarını aç" };
            all.Click += (a, b) => OpenSettingsPage("ms-settings:bluetooth");
            menu.Items.Clear();
            foreach (var it in items) menu.Items.Add(it);
            menu.Items.Add(new Separator());
            menu.Items.Add(all);
        }

        // ---------- Raf: görünüm ve bölme ----------
        void ApplyShelfView()
        {
            string m = _settings.ShelfView;
            ShelfList.ItemTemplate = (DataTemplate)ShelfList.FindResource(m == "List" ? "TplList" : m == "Small" ? "TplSmall" : "TplBig");
            ShelfList.ItemsPanel = (ItemsPanelTemplate)ShelfList.FindResource(m == "List" ? "PanStack" : "PanWrap");
            ViewBtn.Content = m == "List" ? "Liste" : m == "Small" ? "Küçük simge" : "Büyük simge";
        }

        void ShelfView_Click(object s, RoutedEventArgs e)
        {
            _settings.ShelfView = _settings.ShelfView == "Big" ? "Small" : _settings.ShelfView == "Small" ? "List" : "Big";
            _settings.Save();
            ApplyShelfView();
        }

        void Split_Done(object s, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            _settings.DevColWidth = DevCol.ActualWidth;
            _settings.Save();
        }

        // Dizüstü iç ekranı için parlaklık (WMI). Harici monitörlerde desteklenmeyebilir.
        static int? ReadBrightness()
        {
            try
            {
                using var s = new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                foreach (System.Management.ManagementObject o in s.Get())
                    return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch { }
            return null;
        }

        static bool WriteBrightness(int v)
        {
            try
            {
                using var s = new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
                foreach (System.Management.ManagementObject o in s.Get())
                {
                    o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Clamp(v, 0, 100) });
                    return true;
                }
            }
            catch { }
            return false;
        }

        async Task LoadBrightnessAsync()
        {
            var b = await Task.Run(ReadBrightness);
            _brightLoading = true;
            if (b == null)
            {
                BrightSlider.IsEnabled = false;
                BrightText.Text = "Yok";
                BrightSlider.ToolTip = "Bu ekranda parlaklık yazılımla değiştirilemiyor (harici monitör olabilir)";
            }
            else
            {
                BrightSlider.IsEnabled = true;
                BrightSlider.Value = b.Value;
                BrightText.Text = "%" + b.Value;
            }
            _brightLoading = false;
        }

        void Bright_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_brightLoading || BrightText == null) return;
            BrightText.Text = "%" + (int)Math.Round(e.NewValue);
            _brightTimer.Stop();
            _brightTimer.Start(); // sürüklerken her adımda değil, durunca uygula
        }

        // ---------- Ses çıkış cihazı seçimi ----------
        void Out_Click(object s, RoutedEventArgs e)
        {
            var devs = _meter.OutputDevices();
            var menu = new ContextMenu
            {
                PlacementTarget = OutBtn,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
            };
            if (devs.Count == 0) menu.Items.Add(new MenuItem { Header = "Çıkış cihazı bulunamadı", IsEnabled = false });
            foreach (var d in devs)
            {
                var id = d.Id;
                var mi = new MenuItem { Header = d.Name, IsChecked = d.IsDefault };
                mi.Click += (a, b) =>
                {
                    if (_meter.SetDefault(id)) SyncVolume();
                    else Flash("Değişmedi", 3);
                };
                menu.Items.Add(mi);
            }
            _outMenu = menu;
            menu.IsOpen = true;
        }

        // ---------- Kompakt görünümde "yükleniyor" simgesi ----------
        void UpdateBusy()
        {
            bool busy = _preparing > 0 || _bridge.Snapshot().Any(d => (d.Online && d.Pending > 0) || d.XState == 1);
            if (busy && !_spinning)
            {
                _spinning = true;
                DoneIcon.Visibility = Visibility.Collapsed;
                Spin.Visibility = Visibility.Visible;
                SpinRot.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
            }
            else if (!busy && _spinning)
            {
                _spinning = false;
                SpinRot.BeginAnimation(RotateTransform.AngleProperty, null);
                Spin.Visibility = Visibility.Collapsed;
                DoneIcon.Visibility = Visibility.Visible; // bitti: kısa süre tik göster
                _doneUntil = DateTime.Now.AddSeconds(2.5);
            }
            if (!_spinning && DoneIcon.Visibility == Visibility.Visible && DateTime.Now > _doneUntil)
                DoneIcon.Visibility = Visibility.Collapsed;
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

        // ---------- Tray ----------
        public void ShowFromTray()
        {
            if (!IsVisible) Show();
            Reposition();
            Activate();
            RevealNow();
        }

        /// <summary>Kısayol tuşuyla gizli ada geri gelir; o an kullanılan programdan odağı çalmaz.</summary>
        void ShowIfHidden()
        {
            if (IsVisible) return;
            ShowActivated = false;
            Show();
            ShowActivated = true;
            Reposition();
            GuardTick();
        }

        /// <summary>Tray'den açılınca fare uzakta olduğu için ada hemen kapanmasın: 6 sn açık kalır.</summary>
        public void ShowSettingsFromTray()
        {
            ShowFromTray();
            _notifyUntil = DateTime.Now.AddSeconds(6);
            Menu_Settings(this, null);
        }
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
        /// <summary>Kayıt açıksa ve exe başka yere taşındıysa yolu düzeltir (güncelleme aynı yolu kullanır, değişmez).</summary>
        public static void Repair()
        {
            if (DevMode.On) return;
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(Key, true);
                var v = k?.GetValue("Tessa") as string;
                var want = $"\"{Environment.ProcessPath}\"";
                if (v != null && !string.Equals(v, want, StringComparison.OrdinalIgnoreCase)) k.SetValue("Tessa", want);
            }
            catch { }
        }
        public static void Set(bool on)
        {
            if (DevMode.On) return; // test modunda gerçek kayda dokunma
            using var k = Registry.CurrentUser.OpenSubKey(Key, true);
            if (k == null) return;
            if (on) k.SetValue("Tessa", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("Tessa", false);
        }
    }
}
