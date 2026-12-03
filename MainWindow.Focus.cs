using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Tessa
{
    /// <summary>
    /// Zamanlayıcı sekmesi (v28): solda Odak, sağda PC kapatma.
    ///  Odak: Pomodoro (25/5), Uzun (50/10), Serbest (eski sayaç). 4 odaktan sonra uzun mola (Settings.LongRest).
    ///  Odak bitince mola kendiliğinden başlar; mola bitince odak sadece FocusAutoStart ise başlar.
    ///  "Atla" odağı seans saymadan bitirir (çalışılan dakika sayılır). İstatistik focus.json (FocusStats).
    ///  Kapalı ada: odak/mola sürerken solda kalan süre (hava gizlenir, medya modu kapanır; StatusShown kuralı),
    ///  alt kenarda 2 px ilerleme çubuğu. Ada genişliği değişmez (en fazla CompactMaxW). Konu sadece ipucu olarak.
    ///  PC kapatma: shutdown.exe (/s, /r), uyku kendi zamanlayıcımız. 1 dk kala adada "Ertele 10 dk / İptal et".
    /// </summary>
    public partial class MainWindow
    {
        enum FPhase { Focus, Break, LongBreak }

        FPhase _fPhase = FPhase.Focus;
        bool _fRun;           // sayıyor
        bool _fStarted;       // evre başladı (sayıyor ya da duraklatıldı)
        DateTime _fEnd;       // sayarken bitiş
        TimeSpan _fLeft;      // dururken kalan
        TimeSpan _fTotal;     // evrenin toplam süresi
        int _fDone;           // bu turda biten odak (0-4)
        int _fShownSec = -1;
        DateTime _fAccrue;
        bool _fLoading;
        readonly DispatcherTimer _fTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        readonly DispatcherTimer _previewEnd = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        FocusStats _stats;
        readonly FocusAudio _audio = new FocusAudio();
        FlipClock _flip;
        FocusFullWindow _full;
        readonly Ellipse[] _dots = new Ellipse[4];

        const int SessionsPerRound = 4;

        bool FreeMode => _settings.FocusMode == "Free";
        TimeSpan FocusLeft => _fRun ? _fEnd - DateTime.Now : _fLeft;

        TimeSpan PhaseLen(FPhase p)
        {
            int m = p switch
            {
                FPhase.LongBreak => _settings.LongRest,
                FPhase.Break => _settings.FocusMode == "Long" ? _settings.LongBreak : _settings.PomoBreak,
                _ => _settings.FocusMode == "Long" ? _settings.LongFocus : _settings.PomoFocus,
            };
            if (FreeMode && p == FPhase.Focus) return TimeSpan.FromMinutes(Math.Min(Num(FH) * 60 + Num(FM), 99 * 60 + 59));
            return TimeSpan.FromMinutes(Math.Clamp(m, 1, 600));
        }

        // ---------------- Kurulum ----------------
        void InitFocus()
        {
            _fLoading = true;
            _stats = FocusStats.Load();
            _flip = new FlipClock(new FlipKeys());
            FlipHost.Child = _flip;

            for (int i = 0; i < SessionsPerRound; i++)
            {
                var e = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(3, 0, 3, 0) };
                e.SetResourceReference(Shape.StrokeProperty, "Accent");
                _dots[i] = e;
                FocusDots.Children.Add(e);
            }

            FH.Text = _settings.FreeHours.ToString();
            FM.Text = _settings.FreeMinutes.ToString();
            FH.TextChanged += FreeBox_Changed;
            FM.TextChanged += FreeBox_Changed;
            TaskBox.Text = _settings.FocusTask ?? "";
            TaskHint.Visibility = TaskBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            BeepCheck.IsChecked = _settings.FocusBeeps;
            TickCheck.IsChecked = _settings.FocusTick;
            (_settings.FocusBg switch { "Rain" => BgRain, "White" => BgWhite, "Brown" => BgBrown, _ => BgOff }).IsChecked = true;
            BgVol.Value = _settings.FocusBgVol;
            BgVolText.Text = _settings.FocusBgVol + "%";

            UpdateModeLabels();
            (_settings.FocusMode switch { "Long" => ModeLong, "Free" => ModeFree, _ => ModePomo }).IsChecked = true;
            SetPhase(FPhase.Focus, run: false);

            _fTimer.Tick += (s, e) => FocusTick();
            _previewEnd.Tick += (s, e) => { _previewEnd.Stop(); UpdateBgAudio(); };
            Closed += (s, e) => { if (_fRun) AccrueNow(); _stats.Save(); _audio.Stop(); _full?.Close(); };
            _fLoading = false;

            if (DevMode.Shot && Environment.GetEnvironmentVariable("TESSA_DEV_FAKE") == "focus")
            {
                // Test görüntüsü: 3. seans, 18:42 kaldı
                _fDone = 2;
                if (string.IsNullOrEmpty(TaskBox.Text)) TaskBox.Text = "Statik ödevi";
                _fTotal = PhaseLen(FPhase.Focus);
                _fLeft = TimeSpan.FromSeconds(18 * 60 + 42);
                _fStarted = true;
                Resume();
            }
            RenderFocus(animate: false);
        }

        void UpdateModeLabels()
        {
            ModePomo.Content = $"Pomodoro {_settings.PomoFocus}/{_settings.PomoBreak}";
            ModeLong.Content = $"Uzun {_settings.LongFocus}/{_settings.LongBreak}";
        }

        // ---------------- Evreler ----------------
        void SetPhase(FPhase p, bool run)
        {
            _fPhase = p;
            _fTotal = PhaseLen(p);
            _fLeft = _fTotal;
            _fRun = false;
            _fStarted = false;
            _fTimer.Stop();
            if (run) { _fStarted = true; Resume(); StartSound(); }
            UpdateBgAudio();
            RenderFocus(animate: true);
        }

        void Resume()
        {
            _fEnd = DateTime.Now + _fLeft;
            _fAccrue = DateTime.Now;
            _fRun = true;
            _fTimer.Start();
            UpdateBgAudio();
        }

        void Pause()
        {
            if (!_fRun) return;
            AccrueNow();
            _fLeft = _fEnd - DateTime.Now;
            if (_fLeft < TimeSpan.Zero) _fLeft = TimeSpan.Zero;
            _fRun = false;
            _fTimer.Stop();
            _stats.Save();
            UpdateBgAudio();
        }

        void AccrueNow()
        {
            var now = DateTime.Now;
            if (_fRun && _fPhase == FPhase.Focus)
            {
                var sec = (now - _fAccrue).TotalSeconds;
                if (sec > 0 && sec < 120) _stats.Get(now).Seconds += sec; // uyku/bekleme sonrası büyük sıçramayı sayma
            }
            _fAccrue = now;
        }

        void FocusTick()
        {
            if (!_fRun) return;
            AccrueNow();
            var left = _fEnd - DateTime.Now;
            if (left <= TimeSpan.Zero) { PhaseDone(); return; }
            int sec = (int)Math.Ceiling(left.TotalSeconds);
            if (sec != _fShownSec)
            {
                if (_settings.FocusBeeps && sec <= 10) _audio.Beep(0.10f, (1046, 45));
                else if (_settings.FocusTick && _fPhase == FPhase.Focus) _audio.Tick();
                _stats.SaveIfDue();
                RenderFocus(animate: true);
            }
            else RenderProgress();
        }

        void PhaseDone()
        {
            AccrueNow();
            _fRun = false;
            _fTimer.Stop();
            if (_settings.FocusBeeps) _audio.Beep(0.22f, (784, 140), (988, 140), (1318, 260));

            if (FreeMode)
            {
                _stats.Save();
                SetPhase(FPhase.Focus, run: false);
                FocusPhase.Text = "Süre doldu";
                TabTimer.IsChecked = true;
                if (_fsHidden) _timerMissed = true; // tam ekranda ada açılmaz, çıkınca özet
                else { Expand(); _collapse.Start(); }
                return;
            }

            if (_fPhase == FPhase.Focus)
            {
                _fDone = Math.Min(SessionsPerRound, _fDone + 1);
                _stats.Get(DateTime.Now).Sessions++;
                _stats.Save();
                bool longRest = _fDone >= SessionsPerRound;
                SetPhase(longRest ? FPhase.LongBreak : FPhase.Break, run: true);
                FocusAnnounce(longRest ? "Uzun mola zamanı" : "Mola zamanı");
            }
            else
            {
                if (_fPhase == FPhase.LongBreak) _fDone = 0;
                _stats.Save();
                SetPhase(FPhase.Focus, run: _settings.FocusAutoStart);
                FocusAnnounce(_settings.FocusAutoStart ? "Odak başladı" : "Mola bitti");
            }
        }

        /// <summary>Evre geçişi duyurusu. Tam ekranda (oyun/video) sessiz: sadece ses.</summary>
        void FocusAnnounce(string msg)
        {
            if (_fsHidden || _expanded) return;
            Announce(msg);
        }

        void StartSound()
        {
            if (_settings.FocusBeeps) _audio.Beep(0.18f, (660, 110), (880, 160));
        }

        // ---------------- Düğmeler ----------------
        void FocusStart_Click(object s, RoutedEventArgs e)
        {
            if (_fRun) { Pause(); RenderFocus(animate: false); return; }
            if (!_fStarted)
            {
                _fTotal = PhaseLen(_fPhase);
                if (_fTotal <= TimeSpan.Zero) { FocusPhase.Text = "Süre gir"; return; }
                _fLeft = _fTotal;
                _fStarted = true;
                StartSound();
            }
            Resume();
            RenderFocus(animate: true);
            OnTick();
        }

        void FocusReset_Click(object s, RoutedEventArgs e)
        {
            // Dururken ve odağın başındayken tekrar basılırsa seans noktaları da sıfırlanır
            if (!_fStarted && _fPhase == FPhase.Focus) _fDone = 0;
            Pause();
            SetPhase(FPhase.Focus, run: false);
            OnTick();
        }

        void FocusSkip_Click(object s, RoutedEventArgs e)
        {
            if (FreeMode) return;
            bool run = _fRun || _fStarted;
            Pause();
            if (_fPhase == FPhase.Focus) SetPhase(_fDone >= SessionsPerRound ? FPhase.LongBreak : FPhase.Break, run);
            else
            {
                if (_fPhase == FPhase.LongBreak) _fDone = 0;
                SetPhase(FPhase.Focus, run);
            }
            OnTick();
        }

        void FocusMode_Checked(object s, RoutedEventArgs e)
        {
            if (FocusDots == null || _flip == null) return;
            var mode = (string)((FrameworkElement)s).Tag;
            if (!_fLoading && mode == _settings.FocusMode) return;
            if (!_fLoading)
            {
                _settings.FocusMode = mode;
                _settings.Save();
                Pause();
                _fDone = 0;
                SetPhase(FPhase.Focus, run: false);
                OnTick();
            }
        }

        void FreePreset_Click(object s, RoutedEventArgs e)
        {
            int m = int.Parse((string)((Button)s).Tag);
            FH.Text = (m / 60).ToString();
            FM.Text = (m % 60).ToString();
            if (!_fStarted) FocusStart_Click(s, e);
        }

        void FreeBox_Changed(object s, TextChangedEventArgs e)
        {
            if (_fLoading) return;
            _settings.FreeHours = Num(FH);
            _settings.FreeMinutes = Num(FM);
            _settings.Save();
            if (!_fStarted) { _fTotal = _fLeft = PhaseLen(FPhase.Focus); RenderFocus(animate: false); }
        }

        void TaskBox_TextChanged(object s, TextChangedEventArgs e)
        {
            TaskHint.Visibility = TaskBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_fLoading || _settings == null) return;
            _settings.FocusTask = TaskBox.Text;
            _settings.Save();
            RenderFocus(animate: false);
        }

        // ---------------- Çizim ----------------
        double FocusProgress => _fTotal.TotalSeconds <= 0 ? 0 : Math.Clamp(1 - FocusLeft.TotalSeconds / _fTotal.TotalSeconds, 0, 1);

        void RenderProgress()
        {
            double p = FocusProgress;
            FocusProgScale.ScaleX = p;
            CompactProgScale.ScaleX = p;
        }

        void RenderFocus(bool animate)
        {
            if (_flip == null) return;
            var left = FocusLeft;
            _fShownSec = (int)Math.Ceiling(left.TotalSeconds);
            _flip.SetTime(left, animate);
            RenderProgress();

            bool brk = _fPhase != FPhase.Focus;
            var fill = brk ? "SubFg" : "Accent";
            FocusProgFill.SetResourceReference(Border.BackgroundProperty, fill);
            CompactProgFill.SetResourceReference(Border.BackgroundProperty, fill);

            bool free = FreeMode;
            FocusDots.Visibility = free ? Visibility.Collapsed : Visibility.Visible;
            FocusSkipBtn.Visibility = free ? Visibility.Collapsed : Visibility.Visible;
            FocusSkipBtn.Content = brk ? "Molayı atla" : "Atla";
            FocusSkipBtn.ToolTip = brk ? "Molayı bitir, odağa geç" : "Odağı bitir, molaya geç (seans sayılmaz)";
            FreeInput.Visibility = free && !_fStarted ? Visibility.Visible : Visibility.Collapsed;
            FocusNext.Visibility = free && !_fStarted ? Visibility.Collapsed : Visibility.Visible;

            for (int i = 0; i < SessionsPerRound; i++)
            {
                var d = _dots[i];
                if (i < _fDone) d.SetResourceReference(Shape.FillProperty, "Accent");
                else d.SetResourceReference(Shape.FillProperty, "BtnHover");
                d.StrokeThickness = i == _fDone && _fPhase == FPhase.Focus && _fStarted ? 1.5 : 0;
            }

            if (free)
            {
                FocusPhase.Text = _fStarted ? (_fRun ? "Serbest" : "Duraklatıldı") : "Serbest süre";
                FocusNext.Text = _fStarted ? "Bitince ada açılır" : "";
            }
            else
            {
                string ph = _fPhase switch
                {
                    FPhase.Break => "Mola",
                    FPhase.LongBreak => "Uzun mola",
                    _ => $"Odak · {Math.Min(_fDone + 1, SessionsPerRound)}. seans",
                };
                FocusPhase.Text = _fStarted && !_fRun ? ph + " (duraklatıldı)" : ph;
                FocusNext.Text = _fPhase == FPhase.Focus
                    ? (_fDone + 1 >= SessionsPerRound ? $"Sonra {_settings.LongRest} dk uzun mola" : $"Sonra {PhaseLen(FPhase.Break).TotalMinutes:0} dk mola")
                    : $"Sonra {PhaseLen(FPhase.Focus).TotalMinutes:0} dk odak";
            }

            FocusStartBtn.Content = _fRun ? "Duraklat" : _fStarted ? "Devam" : "Başlat";

            // Kapalı ada: ilerleme çubuğu ve konu ipucu
            CompactProg.Visibility = _fStarted ? Visibility.Visible : Visibility.Collapsed;
            var task = _settings.FocusTask?.Trim();
            Compact.ToolTip = _fStarted && !string.IsNullOrEmpty(task) ? task : null;

            RenderToday();
            _full?.Update(left, FocusProgress, _fDone, free ? 0 : SessionsPerRound, _fPhase == FPhase.Focus && _fStarted,
                          brk ? (_fPhase == FPhase.LongBreak ? "Uzun mola" : "Mola") : task, animate, brk);
        }

        // ---------------- Bugün ve son 7 gün ----------------
        void RenderToday()
        {
            var d = _stats.Peek(DateTime.Today);
            FocusToday.Text = d.Sessions == 0 && d.Seconds < 60
                ? "Bugün henüz odak yok"
                : $"Bugün {d.Sessions} seans · {FocusStats.Dur(d.Seconds)}";

            // Mini çubuklar: tek seri, vurgu rengi; en yüksek gün tam boy (en az 25 dk ölçeği)
            var days = Enumerable.Range(0, 7).Select(i => _stats.Peek(DateTime.Today.AddDays(i - 6))).ToList();
            double max = Math.Max(25 * 60, days.Max(x => x.Seconds));
            if (FocusMini.Children.Count != 7)
            {
                FocusMini.Children.Clear();
                for (int i = 0; i < 7; i++)
                {
                    var r = new Border { Width = 4, Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(2, 2, 0, 0) };
                    FocusMini.Children.Add(r);
                }
            }
            for (int i = 0; i < 7; i++)
            {
                var r = (Border)FocusMini.Children[i];
                r.Height = Math.Max(2, 16 * days[i].Seconds / max);
                r.SetResourceReference(Border.BackgroundProperty, days[i].Seconds < 60 ? "BtnHover" : "Accent");
            }
        }

        static readonly string[] DayShort = { "Pz", "Pt", "Sa", "Ça", "Pe", "Cu", "Ct" };

        void FocusSummary_Click(object s, RoutedEventArgs e)
        {
            BuildStatChart();
            StatPop.IsOpen = true;
        }

        /// <summary>Son 7 günün çubuk grafiği: tek seri (odak dakikası), uçları yuvarlak, taban çizgisi, değer ipucunda;
        /// sadece bugünün ve en yüksek günün değeri çubuğun üstünde yazılı.</summary>
        void BuildStatChart()
        {
            StatBody.Children.Clear();
            var days = Enumerable.Range(0, 7).Select(i => DateTime.Today.AddDays(i - 6)).ToList();
            var vals = days.Select(d => _stats.Peek(d)).ToList();
            double max = Math.Max(25 * 60, vals.Max(v => v.Seconds));
            int maxIdx = vals.FindIndex(v => v.Seconds == vals.Max(x => x.Seconds));

            var title = new TextBlock { Text = "Son 7 gün · odak süresi", FontWeight = FontWeights.SemiBold };
            FontKey(title, "F12");
            StatBody.Children.Add(title);

            const double ChartH = 104, BarMax = 84; // üstte değer etiketi için yer
            var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            for (int i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ChartH) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var baseLine = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
            baseLine.SetResourceReference(Border.BackgroundProperty, "Line");
            Grid.SetRow(baseLine, 1); Grid.SetColumnSpan(baseLine, 7);
            grid.Children.Add(baseLine);

            for (int i = 0; i < 7; i++)
            {
                var v = vals[i];
                bool today = i == 6;
                double h = v.Seconds < 30 ? 0 : Math.Max(4, BarMax * v.Seconds / max);
                string tip = $"{days[i]:d MMMM ddd}: {FocusStats.Dur(v.Seconds)} · {v.Sessions} seans";

                // Hedef çubuktan geniş (tüm sütun), ipucu her yerde çıkar
                var hit = new Grid { Background = Brushes.Transparent, ToolTip = tip };
                Grid.SetRow(hit, 1); Grid.SetColumn(hit, i);
                var bar = new Border { Width = 18, Height = h, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(4, 4, 0, 0), Margin = new Thickness(0, 0, 0, 1) };
                bar.SetResourceReference(Border.BackgroundProperty, "Accent");
                if (!today) bar.Opacity = 0.75;
                hit.Children.Add(bar);
                grid.Children.Add(hit);

                if ((today || i == maxIdx) && v.Seconds >= 60)
                {
                    var val = new TextBlock { Text = ShortDur(v.Seconds), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) };
                    val.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                    FontKey(val, "F10");
                    // Değer, çubuğun hemen üstünde
                    val.VerticalAlignment = VerticalAlignment.Bottom;
                    val.Margin = new Thickness(0, 0, 0, h + 3);
                    val.IsHitTestVisible = false;
                    Grid.SetRow(val, 1); Grid.SetColumn(val, i);
                    grid.Children.Add(val);
                }

                var lbl = new TextBlock { Text = today ? "Bugün" : DayShort[(int)days[i].DayOfWeek], HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
                lbl.SetResourceReference(TextBlock.ForegroundProperty, today ? "Fg" : "SubFg");
                if (today) lbl.FontWeight = FontWeights.SemiBold;
                FontKey(lbl, "F10");
                Grid.SetRow(lbl, 2); Grid.SetColumn(lbl, i);
                grid.Children.Add(lbl);
            }
            StatBody.Children.Add(grid);

            double total = vals.Sum(v => v.Seconds);
            int sessions = vals.Sum(v => v.Sessions);
            var foot = new TextBlock { Text = $"Toplam {FocusStats.Dur(total)} · {sessions} seans", Margin = new Thickness(0, 10, 0, 0) };
            foot.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            FontKey(foot, "F11");
            StatBody.Children.Add(foot);
        }

        static string ShortDur(double s)
        {
            int m = (int)(s / 60);
            return m < 60 ? m + " dk" : (m / 60.0).ToString("0.#") + " sa";
        }

        static void FontKey(FrameworkElement el, string key) => el.SetResourceReference(TextBlock.FontSizeProperty, key);

        // ---------------- Sesler ----------------
        void SoundBtn_Click(object s, RoutedEventArgs e) => SoundPop.IsOpen = !SoundPop.IsOpen;

        void FocusSound_Click(object s, RoutedEventArgs e)
        {
            _settings.FocusBeeps = BeepCheck.IsChecked == true;
            _settings.FocusTick = TickCheck.IsChecked == true;
            _settings.Save();
            if (s == BeepCheck && _settings.FocusBeeps) StartSound();
            if (s == TickCheck && _settings.FocusTick) _audio.Tick();
        }

        void FocusBg_Checked(object s, RoutedEventArgs e)
        {
            if (_fLoading || _settings == null) return;
            _settings.FocusBg = (string)((FrameworkElement)s).Tag;
            _settings.Save();
            Preview();
        }

        void BgVol_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
        {
            if (BgVolText == null) return;
            BgVolText.Text = (int)Math.Round(BgVol.Value) + "%";
            if (_fLoading || _settings == null) return;
            _settings.FocusBgVol = (int)Math.Round(BgVol.Value);
            _settings.Save();
            Preview();
        }

        /// <summary>Odak sürmüyorsa seçilen arka plan sesi 4 sn örnek çalar.</summary>
        void Preview()
        {
            if (!(_fRun && _fPhase == FPhase.Focus))
            {
                _previewEnd.Stop();
                _previewEnd.Start();
            }
            UpdateBgAudio();
        }

        void UpdateBgAudio()
        {
            bool on = (_fRun && _fPhase == FPhase.Focus) || _previewEnd.IsEnabled;
            _audio.SetBackground(on ? _settings.FocusBg : "Off", _settings.FocusBgVol);
        }

        // ---------------- Tam ekran sayaç ----------------
        void FocusFull_Click(object s, RoutedEventArgs e)
        {
            if (_full != null) { _full.Activate(); return; }
            _full = new FocusFullWindow(_settings.FocusFullStyle, _shown, _settings.FocusScreen, Hwnd);
            _full.Closed += (s2, e2) => { _full = null; Dispatcher.BeginInvoke(new Action(GuardTick)); };
            _full.Show();
            Collapse();
            RenderFocus(animate: false);
        }

        bool IsFocusFullWindow(IntPtr h) => _full != null && new WindowInteropHelper(_full).Handle == h;

        // ---------------- Ayarlar > Odak ----------------
        bool _focusSetLoading;

        void RefreshFocusSettings()
        {
            _focusSetLoading = true;
            SetPomoF.Text = _settings.PomoFocus.ToString();
            SetPomoB.Text = _settings.PomoBreak.ToString();
            SetLongF.Text = _settings.LongFocus.ToString();
            SetLongB.Text = _settings.LongBreak.ToString();
            SetRest.Text = _settings.LongRest.ToString();
            FocusAutoCheck.IsChecked = _settings.FocusAutoStart;
            (_settings.FocusFullStyle switch { "FlipLight" => FullLight, "Minimal" => FullMin, _ => FullDark }).IsChecked = true;

            FullScreens.Children.Clear();
            var screens = System.Windows.Forms.Screen.AllScreens;
            var opts = new List<(string tag, string text)> { ("", "Adanın ekranı") };
            for (int i = 0; i < screens.Length; i++)
                opts.Add((screens[i].DeviceName, $"Ekran {i + 1}{(screens[i].Primary ? " (ana)" : "")}"));
            if (screens.Length < 2) opts.RemoveRange(1, opts.Count - 1);
            bool any = false;
            foreach (var (tag, text) in opts)
            {
                var rb = new RadioButton { Content = text, Tag = tag, GroupName = "fullscreen" };
                rb.SetResourceReference(StyleProperty, "Opt");
                rb.IsChecked = tag == (_settings.FocusScreen ?? "");
                any |= rb.IsChecked == true;
                rb.Checked += (s, e) =>
                {
                    if (_focusSetLoading) return;
                    _settings.FocusScreen = (string)((RadioButton)s).Tag;
                    _settings.Save();
                };
                FullScreens.Children.Add(rb);
            }
            if (!any) ((RadioButton)FullScreens.Children[0]).IsChecked = true; // kayıtlı ekran artık yok
            _focusSetLoading = false;
        }

        void FocusSet_Changed(object s, TextChangedEventArgs e)
        {
            if (_focusSetLoading || _settings == null) return;
            var tb = (TextBox)s;
            if (!int.TryParse(tb.Text.Trim(), out int v) || v < 1 || v > 600) return;
            switch ((string)tb.Tag)
            {
                case "PomoFocus": _settings.PomoFocus = v; break;
                case "PomoBreak": _settings.PomoBreak = v; break;
                case "LongFocus": _settings.LongFocus = v; break;
                case "LongBreak": _settings.LongBreak = v; break;
                case "LongRest": _settings.LongRest = v; break;
            }
            _settings.Save();
            UpdateModeLabels();
            // Sürmeyen evrenin süresi yeni ayara geçer; süren evre değişmez
            if (!_fStarted) { _fTotal = _fLeft = PhaseLen(_fPhase); RenderFocus(animate: false); }
            else RenderFocus(animate: false);
        }

        void FocusAuto_Click(object s, RoutedEventArgs e)
        {
            _settings.FocusAutoStart = FocusAutoCheck.IsChecked == true;
            _settings.Save();
        }

        void FullStyle_Checked(object s, RoutedEventArgs e)
        {
            if (_focusSetLoading || _settings == null) return;
            _settings.FocusFullStyle = (string)((FrameworkElement)s).Tag;
            _settings.Save();
            if (_full != null) { _full.Close(); FocusFull_Click(null, null); }
        }

        // ================= PC kapatma =================
        string _sdKind;       // off, restart, sleep
        DateTime _sdWhen;
        bool _sdWarned;
        string _sdInput;      // açık giriş: in (Özel) ya da at (Saatinde)

        void SdCard_SizeChanged(object s, SizeChangedEventArgs e)
        {
            // Viewbox içinde: içerik kartın iç genişliğinde dizilir, sığmazsa (büyük yazı) bütün olarak küçülür
            var w = SdCard.ActualWidth - SdCard.Padding.Left - SdCard.Padding.Right;
            if (w > 0) SdBody.Width = w;
        }

        void SdMode_Click(object s, RoutedEventArgs e)
        {
            SdError.Visibility = Visibility.Collapsed;
            var mode = (string)((Button)s).Tag;
            if (SdInput.Visibility == Visibility.Visible && _sdInput == mode) { SdInput.Visibility = Visibility.Collapsed; _sdInput = null; return; }
            _sdInput = mode;
            bool at = mode == "at";
            SdInput.Visibility = Visibility.Visible;
            SdInPanel.Visibility = at ? Visibility.Collapsed : Visibility.Visible;
            SdAtPanel.Visibility = at ? Visibility.Visible : Visibility.Collapsed;
            if (at && string.IsNullOrWhiteSpace(AH.Text))
            {
                var t = DateTime.Now.AddHours(1);
                AH.Text = t.Hour.ToString("00"); AM.Text = t.Minute.ToString("00");
            }
            ((at ? AH : SM)).Focus();
        }

        string SelectedKind => ActSleep.IsChecked == true ? "sleep" : ActRestart.IsChecked == true ? "restart" : "off";

        void ShutdownPreset_Click(object s, RoutedEventArgs e)
        {
            int m = int.Parse((string)((Button)s).Tag);
            Schedule(DateTime.Now.AddMinutes(m), SelectedKind);
        }

        void ShutdownStart_Click(object s, RoutedEventArgs e)
        {
            DateTime when;
            if (_sdInput == "at")
            {
                int h = Num(AH), m = Num(AM);
                if (h > 23 || m > 59) { ShowSdError("Saat hatalı"); return; }
                when = DateTime.Today.AddHours(h).AddMinutes(m);
                if (when <= DateTime.Now) when = when.AddDays(1);
            }
            else
            {
                var d = new TimeSpan(Num(SH), Num(SM), 0);
                if (d <= TimeSpan.Zero) { ShowSdError("Süre gir"); return; }
                when = DateTime.Now + d;
            }
            Schedule(when, SelectedKind);
        }

        void ShowSdError(string msg)
        {
            SdError.Text = msg;
            SdError.Visibility = Visibility.Visible;
        }

        void Schedule(DateTime when, string kind)
        {
            CancelAll();
            int seconds = Math.Max(1, (int)Math.Round((when - DateTime.Now).TotalSeconds));
            if (kind == "sleep") _sleepAt = when; // uyku: shutdown.exe desteklemiyor, kendimiz yaparız
            else
            {
                RunShutdown($"{(kind == "restart" ? "/r" : "/s")} /t {seconds}");
                _shutdownAt = when;
            }
            _sdKind = kind;
            _sdWhen = when;
            _sdWarned = seconds <= 65; // 1 dakikadan kısa planda ayrıca uyarma
            SdError.Visibility = Visibility.Collapsed;
            SdInput.Visibility = Visibility.Collapsed;
            _sdInput = null;
            OnTick();
        }

        void ShutdownCancel_Click(object s, RoutedEventArgs e)
        {
            CancelAll();
            OnTick();
        }

        void SdPostpone_Click(object s, RoutedEventArgs e) => Postpone(10);

        void Postpone(int minutes)
        {
            if (_sdKind == null) return;
            var baseTime = _sdWhen > DateTime.Now ? _sdWhen : DateTime.Now;
            Schedule(baseTime.AddMinutes(minutes), _sdKind);
        }

        void CancelAll()
        {
            if (_shutdownAt.HasValue) RunShutdown("/a");
            _shutdownAt = null;
            _sleepAt = null;
            _sdKind = null;
        }

        static void RunShutdown(string args)
        {
            if (DevMode.On) { DevMode.Log("shutdown.exe " + args + " (test: calistirilmadi)"); return; }
            try
            {
                var p = Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false });
                p?.WaitForExit(3000);
            }
            catch { }
        }

        [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);

        /// <summary>Her saniye (OnTick): kart durumu, 1 dk uyarısı, uyku zamanı. Kalan süre (planlı değilse null).</summary>
        TimeSpan? ShutdownTick(DateTime now)
        {
            var target = _shutdownAt ?? _sleepAt;
            bool planned = target.HasValue;
            SdPlan.Visibility = planned ? Visibility.Collapsed : Visibility.Visible;
            SdStatus.Visibility = planned ? Visibility.Visible : Visibility.Collapsed;
            if (!planned) return null;

            var left = target.Value - now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            ShutdownText.Text = Fmt(left);
            string act = _sdKind == "sleep" ? "Uyku" : _sdKind == "restart" ? "Yeniden başlatma" : "Kapanış";
            string day = target.Value.Date == now.Date ? "" : target.Value.Date == now.Date.AddDays(1) ? "yarın " : target.Value.ToString("dd.MM ");
            SdWhen.Text = $"{act} · {day}{target.Value:HH:mm}";

            if (!_sdWarned && left.TotalSeconds <= 60)
            {
                _sdWarned = true;
                _ = WarnShutdownAsync();
            }

            if (_sleepAt.HasValue && left == TimeSpan.Zero)
            {
                _sleepAt = null;
                _sdKind = null;
                if (DevMode.On) DevMode.Log("uyku (test: yapilmadi)"); else SetSuspendState(false, false, false);
            }
            return left;
        }

        /// <summary>1 dk kala: tray balonu + adada soru (tam ekranda da). Cevap yoksa plan sürer.</summary>
        async Task WarnShutdownAsync()
        {
            string what = _sdKind == "sleep" ? "uykuya geçecek" : _sdKind == "restart" ? "yeniden başlayacak" : "kapanacak";
            var kindAtAsk = _sdKind;
            var whenAtAsk = _sdWhen;
            string msg = $"PC 1 dakika içinde {what}.";
            Tray.Current?.Notify(msg);
            int r = await AskChoiceAsync(msg, new[] { "Ertele 10 dk", "İptal et" }, dismiss: "Tamam");
            if (_sdKind != kindAtAsk || _sdWhen != whenAtAsk) return; // arada elle değişti
            if (r == 0) Postpone(10);
            else if (r == 1) { CancelAll(); OnTick(); }
        }
    }
}
