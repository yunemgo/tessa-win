using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace Tessa
{
    public class PairedDevice
    {
        public string Token { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>Cihazın kendi model kodu (eşleşirken gönderir). Aynı cihaz yeniden eşleşince tanımak için;
        /// eski kayıtlarda boş (o zamanlar Name = model idi).</summary>
        public string Model { get; set; } = "";
        /// <summary>Panoya düşen ekran görüntüsü bu cihaza otomatik gitsin mi?</summary>
        public bool AutoSend { get; set; } = false;
        /// <summary>Raf sekmesindeki cihaz kartının boyutu (kullanıcı köşeden sürükleyerek ayarlar).</summary>
        public double W { get; set; } = 150;
        public double H { get; set; } = 170;
    }

    // ---------------- Ayarlar ----------------
    public class Settings
    {
        public static readonly string Dir = DevMode.On ? DevMode.Dir :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tessa");
        static string FilePath => Path.Combine(Dir, "settings.json");

        /// <summary>Eski sürümlerden kalan klasör kökü ayarı.</summary>
        public string SyncRoot { get; set; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Tessa");
        /// <summary>Yeni kurulumlarda gelen dosyaların varsayılan klasörü: Belgeler\Tessa
        /// (Belgeler OneDrive'a yönlendirilmişse MyDocuments onu döndürür).</summary>
        public static string DefaultInbox =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tessa");
        /// <summary>v12 ve öncesinin sabit varsayılanı. Ayar dosyasında InboxPath hiç yazılmamışsa ve bu klasör
        /// varsa eski kullanıcı bunu kullanıyordur: korunur.</summary>
        static string LegacyInbox =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Masaüstü", "3-1", "tessa");
        /// <summary>Cihazlardan gelen dosyaların kaydedildiği klasör.</summary>
        public string InboxPath { get; set; } = DefaultInbox;
        public string Theme { get; set; } = "Lavanta";
        /// <summary>Dark, Light ya da System (Windows'a uy). Eski ayar dosyasında yoksa seçili temanın kendi türü yazılır.</summary>
        public string ThemeMode { get; set; }
        /// <summary>Vurgu rengi Windows'tan gelsin.</summary>
        public bool UseWinAccent { get; set; } = false;
        /// <summary>Ada saydamlığı (yüzde). 0 = temanın kendi değeri (koyu %95, açık %96).</summary>
        public int Opacity { get; set; } = 0;
        /// <summary>Köşe yuvarlaklığı: Az, Normal, Cok.</summary>
        public string Corners { get; set; } = "Normal";
        /// <summary>Yazı boyutu: Small, Normal, Large.</summary>
        public string FontScale { get; set; } = "Normal";
        /// <summary>Animasyon hızı: Fast, Normal, Off.</summary>
        public string AnimSpeed { get; set; } = "Normal";
        /// <summary>Özel renk seçiciyle oluşturulan, henüz kaydedilmemiş kombinasyon (Theme = "Özel" iken kullanılır).</summary>
        public PaletteCore CustomTheme { get; set; }
        /// <summary>Ayarlar > Tema > Renkler: paletin vurgusunun yerine (sadece vurgu). null = paletin kendi rengi. Palet seçince sıfırlanır.</summary>
        public string AccentOverride { get; set; }
        /// <summary>"Paletimi kaydet" ile saklanan paletler.</summary>
        public List<PaletteCore> MyPalettes { get; set; } = new List<PaletteCore>();
        /// <summary>Raf görünümü: Big, Small, List.</summary>
        public string ShelfView { get; set; } = "Big";
        /// <summary>Cihaz kartlarının düzeni: Side (yan yana) ya da Stack (alt alta; 3-4 cihazda 2x2).</summary>
        public string CardLayout { get; set; } = "Side";
        /// <summary>Eski sürümlerde raf/cihaz ayracının konumu; artık kullanılmıyor (ayar dosyası uyumu için duruyor).</summary>
        public double DevColWidth { get; set; } = 332;
        /// <summary>Eşleşmiş cihazlar (en fazla 4). Her birinin kendi gizli anahtarı var.</summary>
        public List<PairedDevice> Devices { get; set; } = new List<PairedDevice>();
        /// <summary>Panoya kopyalanan görüntüyü (Win+Shift+S vb.) otomatik cihaza gönder.</summary>
        public bool AutoClipboard { get; set; } = false;
        public List<string> CalendarUrls { get; set; } = new List<string>();
        public List<string> Shelf { get; set; } = new List<string>();
        /// <summary>Dönüştür sekmesi: çıktılar kaynağın yanına değil Belgeler\Tessa\Dönüştürülenler klasörüne.</summary>
        public bool ConvertToFolder { get; set; } = false;
        public static string ConvertDir => Path.Combine(DefaultInbox, "Dönüştürülenler");
        /// <summary>İlk açılış sihirbazı bitti ya da kapatıldı. Eski ayar dosyasında yoksa ve eşleşmiş cihaz varsa
        /// (mevcut kullanıcı) Load bunu true yapar: sihirbaz sadece yeni kullanıcıya çıkar.</summary>
        public bool WizardDone { get; set; } = false;

        // Hava durumu (Open-Meteo). Konum: seçilen şehir ya da "Konumumu kullan" (her güncellemede yeniden alınır).
        public bool WeatherOn { get; set; } = true;
        public bool WeatherUseLocation { get; set; } = false;
        public string WeatherCity { get; set; }
        public double? WeatherLat { get; set; }
        public double? WeatherLon { get; set; }
        /// <summary>İlk açılıştaki "konumun kullanılsın mı?" sorusu soruldu.</summary>
        public bool WeatherAsked { get; set; } = false;
        /// <summary>Nominatim önbelleği: son sorulan nokta ve adı (konum ~5 km'den fazla değişmezse yeniden sorulmaz).</summary>
        public double? WeatherRevLat { get; set; }
        public double? WeatherRevLon { get; set; }
        public string WeatherRevName { get; set; }

        // Odak (Zamanlayıcı sekmesi). Süreler dakika.
        public string FocusMode { get; set; } = "Pomo"; // Pomo, Long, Free
        public int PomoFocus { get; set; } = 25;
        public int PomoBreak { get; set; } = 5;
        public int LongFocus { get; set; } = 50;
        public int LongBreak { get; set; } = 10;
        /// <summary>4 odaktan sonraki uzun mola.</summary>
        public int LongRest { get; set; } = 15;
        public bool FocusAutoStart { get; set; } = false;
        public int FreeHours { get; set; } = 0;
        public int FreeMinutes { get; set; } = 15;
        public string FocusTask { get; set; } = "";
        public bool FocusBeeps { get; set; } = true;
        public bool FocusTick { get; set; } = false;
        /// <summary>Arka plan sesi: Off ya da S1/S2/S3 (kullanıcının ses slotu). v28'in Rain/White/Brown değerleri Off sayılır.</summary>
        public string FocusBg { get; set; } = "Off";
        /// <summary>Kullanıcının 3 ses slotu. File = sounds klasöründeki kopyanın adı (boş = slot boş).</summary>
        public List<SoundSlot> FocusSlots { get; set; } = new List<SoundSlot>();
        /// <summary>Arka plan sesi molada da çalsın.</summary>
        public bool FocusBgBreak { get; set; } = false;
        /// <summary>Kullanıcı seslerinin kopyalandığı klasör.</summary>
        public static string SoundsDir => Path.Combine(Dir, "sounds");

        /// <summary>Slot sayısını 3'e tamamlar, geçersiz seçimi Kapalı yapar.</summary>
        void FixFocusSounds()
        {
            FocusSlots ??= new List<SoundSlot>();
            while (FocusSlots.Count < 3) FocusSlots.Add(new SoundSlot());
            if (FocusSlots.Count > 3) FocusSlots.RemoveRange(3, FocusSlots.Count - 3);
            for (int i = 0; i < 3; i++) FocusSlots[i] ??= new SoundSlot();
            int sel = FocusBg is "S1" or "S2" or "S3" ? FocusBg[1] - '1' : -1;
            if (sel < 0 || string.IsNullOrEmpty(FocusSlots[sel].File)) FocusBg = "Off";
        }
        public int FocusBgVol { get; set; } = 40;
        /// <summary>Tam ekran sayaç: FlipDark, FlipLight, Minimal.</summary>
        public string FocusFullStyle { get; set; } = "FlipDark";
        /// <summary>Tam ekran sayacın monitörü (Screen.DeviceName). Boş = adanın ekranı.</summary>
        public string FocusScreen { get; set; } = "";

        /// <summary>Sihirbaz kendiliğinden açılsın mı (Ayarlar'daki buton bunu sormaz).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool NeedsWizard => !WizardDone && Devices.Count == 0;

        public static Settings Load()
        {
            try
            {
                // Eski "Yuzey" adından taşı (tema, takvim, raf korunur)
                var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Yuzey", "settings.json");
                if (!DevMode.On && !File.Exists(FilePath) && File.Exists(old))
                {
                    Directory.CreateDirectory(Dir);
                    File.Copy(old, FilePath);
                }
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    var st = JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
                    // Eski ayar dosyasında InboxPath yoksa eski varsayılanı (klasör varsa) koru
                    try
                    {
                        using var doc = JsonDocument.Parse(json);
                        if (!doc.RootElement.TryGetProperty(nameof(InboxPath), out _) && Directory.Exists(LegacyInbox))
                            st.InboxPath = LegacyInbox;
                        // v13 ve öncesi: eşleşmesi olan kullanıcıya sihirbaz çıkmasın
                        if (!doc.RootElement.TryGetProperty(nameof(WizardDone), out _) && st.Devices.Count > 0)
                            st.WizardDone = true;
                    }
                    catch { }
                    if (string.IsNullOrWhiteSpace(st.InboxPath)) st.InboxPath = DefaultInbox;
                    if (st.SyncRoot.EndsWith("\\Yuzey", StringComparison.OrdinalIgnoreCase))
                        st.SyncRoot = st.SyncRoot.Substring(0, st.SyncRoot.Length - 5) + "Tessa";
                    st.FixFocusSounds();
                    return st;
                }
            }
            catch { }
            var fresh = new Settings();
            fresh.FixFocusSounds();
            return fresh;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
    }

    /// <summary>Odak arka plan sesi slotu.</summary>
    public class SoundSlot
    {
        /// <summary>Kullanıcının verdiği ad (boş = "Ses N").</summary>
        public string Name { get; set; } = "";
        /// <summary>Settings.SoundsDir içindeki kopyanın dosya adı. Boş = slot boş.</summary>
        public string File { get; set; } = "";
        /// <summary>Orijinal dosyanın adı (ipucu olarak gösterilir).</summary>
        public string Source { get; set; } = "";
    }

    // ---------------- Raf öğesi ----------------
    public class ShelfItem
    {
        public string Path { get; }
        public string Name { get; }
        public ImageSource Icon { get; }
        public bool IsDir { get; }
        public override string ToString() => Name; // erişilebilirlik (ekran okuyucu, UI Automation) adı

        static readonly string[] ImgExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

        public ShelfItem(string path)
        {
            Path = path;
            Name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(Name)) Name = path;
            IsDir = Directory.Exists(path);
            Icon = MakeIcon(path);
        }

        static ImageSource MakeIcon(string path)
        {
            if (ImgExt.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant()))
            {
                try
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.UriSource = new Uri(path);
                    b.DecodePixelWidth = 80; // küçük önizleme -> az RAM
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.EndInit();
                    b.Freeze();
                    return b;
                }
                catch { }
            }
            return ShellIcon(path);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        static ImageSource ShellIcon(string path)
        {
            try
            {
                var info = new SHFILEINFO();
                SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), 0x100 /*SHGFI_ICON | LARGE*/);
                if (info.hIcon == IntPtr.Zero) return null;
                var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                DestroyIcon(info.hIcon);
                src.Freeze();
                return src;
            }
            catch { return null; }
        }
    }

    // ---------------- Medya (Windows'un kendi medya oturumları) ----------------
    // Tüm işlemler UI thread'inde yapılır; WinRT event'leri Dispatcher'a aktarılır.
    public class MediaService
    {
        readonly System.Windows.Threading.Dispatcher _ui;
        GlobalSystemMediaTransportControlsSessionManager _mgr;
        GlobalSystemMediaTransportControlsSession _s;
        string _sid = "";

        public event Action Changed;
        public string Title = "", Artist = "", AppName = "";
        public bool IsPlaying, HasSession;
        public byte[] ArtBytes;

        public MediaService(System.Windows.Threading.Dispatcher ui) { _ui = ui; }

        void Ui(Action a) => _ui.BeginInvoke(a);

        public async Task InitAsync()
        {
            _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _mgr.SessionsChanged += (m, e) => Ui(Poll);
            _mgr.CurrentSessionChanged += (m, e) => Ui(Poll);
            Poll();
        }

        static bool Playing(GlobalSystemMediaTransportControlsSession s)
        {
            try { return s?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
            catch { return false; }
        }

        /// <summary>Çalan oturumu seçer. Birden fazla uygulama varsa ÇALAN olan kazanır.</summary>
        public void Poll()
        {
            if (_mgr == null) return;
            try
            {
                var sessions = _mgr.GetSessions();
                var best = sessions.FirstOrDefault(Playing)
                           ?? (_s != null ? sessions.FirstOrDefault(x => x.SourceAppUserModelId == _sid) : null)
                           ?? _mgr.GetCurrentSession()
                           ?? sessions.FirstOrDefault();
                var id = best?.SourceAppUserModelId ?? "";
                if (id != _sid || (best == null) != (_s == null))
                {
                    Attach(best);
                }
                else
                {
                    var p = Playing(_s);
                    if (p != IsPlaying) { IsPlaying = p; Changed?.Invoke(); }
                }
            }
            catch { }
        }

        void Attach(GlobalSystemMediaTransportControlsSession s)
        {
            if (_s != null)
            {
                try { _s.MediaPropertiesChanged -= OnProps; _s.PlaybackInfoChanged -= OnPlayback; } catch { }
            }
            _s = s;
            _sid = s?.SourceAppUserModelId ?? "";
            if (_s != null)
            {
                _s.MediaPropertiesChanged += OnProps;
                _s.PlaybackInfoChanged += OnPlayback;
            }
            _ = RefreshAsync();
        }

        void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => Ui(() => _ = RefreshAsync());
        void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => Ui(Poll);

        async Task RefreshAsync()
        {
            var s = _s;
            HasSession = s != null;
            if (s == null)
            {
                Title = Artist = AppName = ""; IsPlaying = false; ArtBytes = null;
                Changed?.Invoke();
                return;
            }
            try
            {
                var p = await s.TryGetMediaPropertiesAsync();
                if (s != _s) return; // bu arada oturum değişti
                Title = p?.Title ?? "";
                Artist = p?.Artist ?? "";
                AppName = CleanApp(s.SourceAppUserModelId);
                IsPlaying = Playing(s);
                ArtBytes = null;
                if (p?.Thumbnail != null)
                {
                    using var ras = await p.Thumbnail.OpenReadAsync();
                    using var st = ras.AsStreamForRead();
                    using var ms = new MemoryStream();
                    await st.CopyToAsync(ms);
                    ArtBytes = ms.ToArray();
                }
            }
            catch { }
            Changed?.Invoke();
        }

        static string CleanApp(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            var n = id.Split('!').Last();
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
            if (n.Contains('_') && n.Contains('.')) n = n.Split('_')[0].Split('.').Last(); // Store uygulamaları
            return n;
        }

        public static ImageSource ToImage(byte[] bytes, int width)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.StreamSource = new MemoryStream(bytes);
                b.DecodePixelWidth = width;
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }
        }

        // Bazı uygulamalar (ör. tarayıcıdaki videolar) "sonraki" komutunu desteklemiyor.
        // O durumda klavyedeki medya tuşunu taklit ediyoruz.
        async Task Do(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> f, byte fallbackKey)
        {
            bool ok = false;
            try { if (_s != null) ok = await f(_s); } catch { }
            if (!ok) VolKeys.Press(fallbackKey);
            await Task.Delay(300);
            Poll();
        }

        public Task PlayPause() => Do(x => x.TryTogglePlayPauseAsync(), 0xB3); // VK_MEDIA_PLAY_PAUSE
        public Task Next() => Do(x => x.TrySkipNextAsync(), 0xB0);            // VK_MEDIA_NEXT_TRACK
        public Task Prev() => Do(x => x.TrySkipPreviousAsync(), 0xB1);        // VK_MEDIA_PREV_TRACK
    }
}
