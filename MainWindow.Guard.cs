using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Tessa
{
    /// <summary>
    /// Tam ekranda adanın geri gelme süreleri (milisaniye). Sadece tam ekranda kullanılır; ayarlamak için burayı değiştir.
    /// </summary>
    static class PeekTiming
    {
        /// <summary>İmleç ekranın üst ortasında bu kadar kalınca gizli ada küçük (kapalı) haliyle görünür.</summary>
        public const int ShowDwellMs = 300;
        /// <summary>İmleç küçük adanın üstünde bu kadar daha kalınca ada büyüyüp açılır.</summary>
        public const int ExpandDwellMs = 600;
        /// <summary>Fare küçük adadan uzaklaştıktan bu kadar sonra ada tekrar gizlenir.</summary>
        public const int HideDelayMs = 400;
    }

    /// <summary>
    /// Adanın her zaman üstte kalması ve sadece gerçek tam ekranda gizlenmesi.
    ///  - Windows (explorer) bazen topmost pencereleri normal pencerelerin altına itiyor; WS_EX_TOPMOST bayrağı
    ///    kaldığı için WPF bunu fark etmiyor. 500 ms'de bir (ve ön plan penceresi değişince hemen) üstümüzde
    ///    topmost olmayan görünür bir pencere var mı bakılır; varsa ada tekrar en üste alınır.
    ///  - Tam ekran: ön plandaki pencere adanın monitörünü tamamen kaplıyorsa. Başlık çubuğu olan pencere ve
    ///    masaüstü/görev çubuğu asla tam ekran sayılmaz; büyütülmüş (IsZoomed) pencere de sayılmaz (otomatik gizlenen
    ///    görev çubuğunda monitörü kaplar), tek istisna büyütülmüş Chrome'da F11 (bkz. IsFullscreen).
    ///  - Tam ekranda ada saydamlaşır (tıklamalar alttaki pencereye geçer). İki aşamalı geri gelme (süreler PeekTiming):
    ///    imleç üst ortada bekleyince önce küçük ada görünür, küçük adanın üstünde beklemeye devam edince açılır.
    ///    Fare uzaklaşınca sırayla: açıksa küçülür (normal kapanma), sonra gizlenir. Tam ekranda fare değince
    ///    hemen açılmaz (Island_MouseEnter), tam ekran dışında davranış aynıdır.
    /// </summary>
    public partial class MainWindow
    {
        readonly DispatcherTimer _guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly DispatcherTimer _peekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        readonly DispatcherTimer _announceEnd = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        WinEventProc _fgProc; // GC toplamasın
        IntPtr _fgHook;
        bool _fs, _fsHidden, _announcing, _timerMissed;
        bool _peekShown; // tam ekranda üst ortadan çağrılan küçük ada görünüyor
        int _missedFiles;
        DateTime _peekSince = DateTime.MinValue, _overSince = DateTime.MinValue, _leaveSince = DateTime.MinValue;

        /// <summary>Test/hata ayıklama için: tam ekran olarak algılandı mı, ada gizli mi.</summary>
        internal bool IsFullscreenHidden => _fsHidden;

        void SetupGuard()
        {
            _guard.Tick += (s, e) => GuardTick();
            _guard.Start();
            _peekTimer.Tick += (s, e) => PeekTick();
            _announceEnd.Tick += (s, e) => EndAnnounce();
            _fgProc = (hook, ev, hwnd, idObj, idChild, thread, time) =>
            {
                GuardTick();
                // Bazı geçişlerde (masaüstünü göster, görev değiştirme) sıra biraz sonra bozuluyor
                Dispatcher.BeginInvoke(new Action(GuardTick), DispatcherPriority.Background);
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                t.Tick += (s2, e2) => { t.Stop(); GuardTick(); };
                t.Start();
            };
            _fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _fgProc, 0, 0, WINEVENT_OUTOFCONTEXT);
            Closed += (s, e) => { if (_fgHook != IntPtr.Zero) UnhookWinEvent(_fgHook); };
        }

        IntPtr Hwnd => new WindowInteropHelper(this).Handle;

        void GuardTick()
        {
            var h = Hwnd;
            if (h == IntPtr.Zero || !IsVisible) return;

            var fg = GetForegroundWindow();
            // Kendi penceremiz (ada, Onay penceresi...) öne gelince tam ekran durumu değişmesin
            if (!IsOwnWindow(fg) || IsFocusFullWindow(fg)) // tam ekran sayaç gerçek tam ekran gibi sayılır
            {
                bool fs = IsFullscreen(fg, h);
                if (fs != _fs) DevMode.Log("fullscreen=" + fs + " fg=" + Describe(fg));
                _fs = fs;
            }

            if (_fs) { if (!_peekTimer.IsEnabled) _peekTimer.Start(); }
            else if (_peekTimer.IsEnabled || _peekShown) { _peekTimer.Stop(); _peekShown = false; ResetPeek(); }

            bool wantHidden = _fs && !_expanded && !_peekShown && !_announcing && !_dragOver && !_draggingOut
                              && _ask == null && !_confirming && !WizOpen;
            SetFsHidden(wantHidden);

            // Gizliyken üstte kalmaya uğraşma (tam ekran oyunu/videoyu rahatsız etmesin)
            if (!_fsHidden && NeedsRaise(h)) { DevMode.Log("raise (fg=" + Describe(fg) + ")"); RaiseTop(h); }
        }

        static string Describe(IntPtr h)
        {
            var c = new StringBuilder(256);
            GetClassName(h, c, 256);
            return c + (IsZoomed(h) ? " zoomed" : "") + ((GetWindowLong(h, -16) & WS_CAPTION) == WS_CAPTION ? " caption" : "");
        }

        void SetFsHidden(bool hide)
        {
            if (hide == _fsHidden) return;
            _fsHidden = hide;
            DevMode.Log(hide ? "ada gizlendi" : "ada gorunur");
            Island.BeginAnimation(OpacityProperty, new DoubleAnimation(hide ? 0 : 1, TimeSpan.FromMilliseconds(Look.Ms(hide ? 180 : 140))));
            ResetPeek();
            if (hide) return;

            RaiseTop(Hwnd);
            if (!_fs && !_expanded) ShowMissedSummary(); // tam ekrandan çıkıldı
        }

        /// <summary>Tam ekranda kaçırılanların kısa özeti (ada normal görünür olunca).</summary>
        void ShowMissedSummary()
        {
            string msg = null;
            if (_missedFiles > 0) msg = _missedFiles == 1 ? "1 dosya geldi" : _missedFiles + " dosya geldi";
            else if (_timerMissed) msg = "Süre doldu";
            _missedFiles = 0; _timerMissed = false;
            if (msg != null) Announce(msg);
        }

        // ---------- Üst ortaya imleçle geri getirme ----------
        void ResetPeek() { _peekSince = _overSince = _leaveSince = DateTime.MinValue; }

        static bool Elapsed(ref DateTime since, int ms)
        {
            if (since == DateTime.MinValue) { since = DateTime.Now; return false; }
            return (DateTime.Now - since).TotalMilliseconds >= ms;
        }

        /// <summary>Sadece tam ekranda çalışır (100 ms). Aşamalar: gizli -> küçük ada -> açık ada, geri dönüş ters sırada.</summary>
        void PeekTick()
        {
            if (!_fs) { _peekTimer.Stop(); _peekShown = false; ResetPeek(); return; }
            if (_expanded) { ResetPeek(); return; } // açıkken kapanmayı normal _collapse yapar

            bool zone = CursorInTopZone();
            if (_fsHidden)
            {
                // 1. aşama: üst ortada bekle -> küçük ada
                _overSince = _leaveSince = DateTime.MinValue;
                if (!zone) { _peekSince = DateTime.MinValue; return; }
                if (!Elapsed(ref _peekSince, PeekTiming.ShowDwellMs)) return;
                DevMode.Log("ust orta: kucuk ada");
                _peekShown = true;
                GuardTick();
                return;
            }

            // Küçük ada görünüyor (üst ortadan çağrıldı ya da duyuru)
            if (zone || CursorOverIsland())
            {
                _leaveSince = DateTime.MinValue;
                // 2. aşama: küçük adanın üstünde beklemeye devam -> açıl
                if (!Elapsed(ref _overSince, PeekTiming.ExpandDwellMs)) return;
                _overSince = DateTime.MinValue;
                DevMode.Log("kucuk adanin ustunde: aciliyor");
                if (_missedFiles > 0)
                {
                    TabShelf.IsChecked = true;
                    Note(_missedFiles == 1 ? "1 dosya geldi" : _missedFiles + " dosya geldi");
                    _missedFiles = 0;
                }
                if (_timerMissed) { TabTimer.IsChecked = true; _timerMissed = false; }
                Expand();
                _collapse.Start(); // fare uzaklaşınca normal kapanma; sonra küçük ada, sonra gizlenme
                return;
            }

            _overSince = DateTime.MinValue;
            if (!_peekShown) return;
            // Fare uzaklaştı: küçük ada bir süre sonra gizlenir
            if (!Elapsed(ref _leaveSince, PeekTiming.HideDelayMs)) return;
            DevMode.Log("fare uzakta: kucuk ada gizleniyor");
            _peekShown = false;
            GuardTick();
        }

        /// <summary>İmleç adanın monitöründe en üst satırda, adanın ortasına yakın mı.</summary>
        bool CursorInTopZone()
        {
            var h = Hwnd;
            if (!GetCursorPos(out var p) || !GetWindowRect(h, out var wr)) return false;
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref mi)) return false;
            int cx = (wr.L + wr.R) / 2;
            double scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
            int half = (int)(CW * scale / 2) + (int)(30 * scale);
            return p.Y <= mi.rcMonitor.T + (int)(3 * scale) && Math.Abs(p.X - cx) <= half
                   && p.X >= mi.rcMonitor.L && p.X < mi.rcMonitor.R;
        }

        /// <summary>
        /// İmleç gerçekten adanın üstünde mi. Ada imlecin altında belirince (üst ortadan açılma) fare hareket
        /// etmediği sürece WPF MouseEnter almaz; IsMouseOver tek başına yetmez.
        /// </summary>
        bool CursorOverIsland()
        {
            if (!IsVisible || !GetCursorPos(out var p)) return false;
            try
            {
                var tl = Island.PointToScreen(new Point(0, 0));
                var br = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
                return p.X >= tl.X && p.X <= br.X && p.Y >= tl.Y - 2 && p.Y <= br.Y;
            }
            catch { return false; }
        }

        /// <summary>Kısayol, tray ya da ikinci açılış: tam ekranda gizli olsa bile kısa süre göster.</summary>
        void RevealNow()
        {
            if (!IsVisible) ShowIfHidden();
            RaiseTop(Hwnd);
        }

        // ---------- Açılış / "Tessa açık" animasyonu ----------
        /// <summary>Ada kısa süre büyür, ortada mesaj yazar, sonra küçülür. Ada açıkken ya da sihirbazda bir şey yapmaz.</summary>
        internal void Announce(string text)
        {
            if (_expanded || WizOpen) return;
            AnnounceText.Text = text;
            _announcing = true;
            DevMode.Log("duyuru: " + text);
            GuardTick(); // tam ekranda gizliyse görünür olsun
            _announceEnd.Stop();
            _announceEnd.Start();
            Animate(Math.Max(CW, 236), 40, 380, new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut });
            Fade(Compact, 0, 120, null);
            AnnounceText.Visibility = Visibility.Visible;
            Fade(AnnounceText, 1, 220, null, 120);
        }

        void EndAnnounce()
        {
            _announceEnd.Stop();
            if (!_announcing) return;
            _announcing = false;
            Fade(AnnounceText, 0, 140, () => { if (!_announcing) AnnounceText.Visibility = Visibility.Collapsed; });
            if (!_expanded)
            {
                Animate(CW, CH, 300, new CubicEase { EasingMode = EasingMode.EaseInOut });
                Compact.Visibility = Visibility.Visible;
                Fade(Compact, 1, 200, null, 140);
            }
            GuardTick();
        }

        /// <summary>Expand başlarken duyuru varsa hemen kaldır (çakışmasın).</summary>
        void CancelAnnounce()
        {
            if (!_announcing) return;
            _announceEnd.Stop();
            _announcing = false;
            AnnounceText.BeginAnimation(OpacityProperty, null);
            AnnounceText.Opacity = 0;
            AnnounceText.Visibility = Visibility.Collapsed;
        }

        /// <summary>İkinci kez açılmaya çalışıldı (App'ten sinyal).</summary>
        internal void OnSecondLaunch()
        {
            RevealNow();
            if (_expanded) return;
            Announce("Tessa açık");
        }

        // ---------- Tam ekran algılama ----------
        static readonly HashSet<string> ShellClasses = new HashSet<string>
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow",
            "Windows.UI.Core.CoreWindow", "ForegroundStaging", "MultitaskingViewFrame", "TaskListThumbnailWnd",
        };

        static bool IsOwnWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out uint pid);
            return pid == (uint)Environment.ProcessId;
        }

        /// <summary>fg, ada penceresinin (self) bulunduğu monitörü tamamen kaplayan gerçek tam ekran pencere mi.</summary>
        internal static bool IsFullscreen(IntPtr fg, IntPtr self)
        {
            if (fg == IntPtr.Zero || !IsWindowVisible(fg)) return false;
            var cls = new StringBuilder(256);
            GetClassName(fg, cls, 256);
            if (ShellClasses.Contains(cls.ToString())) return false;
            if (DwmGetWindowAttribute(fg, 14 /*DWMWA_CLOAKED*/, out int cloaked, 4) == 0 && cloaked != 0) return false;

            // Başlık çubuğu olan pencere asla tam ekran değil (büyütülmüş Chrome/Claude vb.)
            int style = GetWindowLong(fg, -16);
            if ((style & WS_CAPTION) == WS_CAPTION) return false;
            // Büyütülmüş pencere (otomatik gizlenen görev çubuğunda monitörü tamamen kaplar) tam ekran sayılmaz.
            // İstisna: Chrome büyütülmüşken F11 -> IsZoomed kalır ama başlık ve çerçeve kalkar ve Windows'un kendisi
            // de "tam ekran uygulama" der (QUNS_BUSY / D3D / sunum). Ölçüm: 2026-12-03, Chrome F11 quns=2, büyütülmüş quns=5.
            if (IsZoomed(fg))
            {
                if ((style & WS_THICKFRAME) != 0) return false;
                if (SHQueryUserNotificationState(out int q) != 0 || q < 2 || q > 4) return false;
            }

            var mon = MonitorFromWindow(fg, 2);
            if (mon != MonitorFromWindow(self, 2)) return false;
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(mon, ref mi)) return false;
            if (!GetWindowRect(fg, out var r)) return false;
            var m = mi.rcMonitor;
            return r.L <= m.L && r.T <= m.T && r.R >= m.R && r.B >= m.B;
        }

        // ---------- Topmost koruması ----------
        /// <summary>Üstümüzde topmost olmayan görünür bir pencere var mı (ya da bayrak kaybolmuş mu).</summary>
        static bool NeedsRaise(IntPtr self)
        {
            if ((GetWindowLong(self, -20) & WS_EX_TOPMOST) == 0) return true;
            int n = 0;
            for (var w = GetWindow(self, GW_HWNDPREV); w != IntPtr.Zero && n < 2000; w = GetWindow(w, GW_HWNDPREV), n++)
            {
                if ((GetWindowLong(w, -20) & WS_EX_TOPMOST) != 0) continue;
                if (!IsWindowVisible(w)) continue;
                if (DwmGetWindowAttribute(w, 14, out int cloaked, 4) == 0 && cloaked != 0) continue;
                return true;
            }
            return false;
        }

        static void RaiseTop(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            SetWindowPos(h, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        // ---------- Win32 ----------
        const int WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_EX_TOPMOST = 0x8;
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        const uint GW_HWNDPREV = 3, SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
        const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0;

        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
    }
}
