using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace Tessa
{
    /// <summary>
    /// İlk açılış sihirbazı: hoş geldin, Firewall, ağ profili, gelen klasörü, Windows ile başlat, eşleşme, bitiş.
    /// Ada penceresinin içinde açılır (üst çubuk ve sayfalar gizlenir). Her adım atlanabilir; hiçbir ayar ve eşleşme
    /// silinmez. Yeni kullanıcıda kendiliğinden açılır (Settings.NeedsWizard), Ayarlar'dan her zaman açılabilir.
    /// </summary>
    public partial class MainWindow
    {
        const int WizFw = 1, WizNet = 2, WizInboxStep = 3, WizStart = 4, WizPair = 5, WizLast = 6;
        const string ApkUrl = "https://github.com/yunemgo/tessa-phone/releases/latest";

        static readonly string[] WizTitles =
        {
            "Kurulum", "Güvenlik duvarı", "Ağ türü", "Gelen dosyalar", "Otomatik başlatma", "Cihazı eşleştir", "Hazır",
        };

        int _wizStep;
        bool _wizBusy;       // UAC / kontrol sürüyor
        bool _wizFwOk, _wizNetOk;
        int _wizDevCount;    // sihirbaz açıldığında eşleşmiş cihaz sayısı
        string _wizPairedName;
        readonly List<int> _wizPublic = new List<int>();

        bool WizOpen => Wiz.Visibility == Visibility.Visible;

        void Wiz_Open(object s, RoutedEventArgs e) => OpenWizard();

        void OpenWizard()
        {
            _wizDevCount = _bridge.Snapshot().Count;
            _wizPairedName = null;
            // Kayıtlı bir tercih yoksa (ilk kurulum) varsayılan açık; sonradan açılınca mevcut durum gösterilir
            WizStartup.IsChecked = _settings.WizardDone ? Startup.IsEnabled() : true;
            if (WizDots.Children.Count == 0)
                for (int i = 0; i <= WizLast; i++)
                    WizDots.Children.Add(new Ellipse { Width = 7, Height = 7, Margin = new Thickness(3, 0, 3, 0) });
            TopBar.Visibility = Visibility.Hidden;
            Pages.Visibility = Visibility.Hidden;
            Wiz.Visibility = Visibility.Visible;
            Expand();
            WizGo(0);
        }

        /// <summary>× ya da Bitir: sihirbaz bir daha kendiliğinden açılmaz; sunucu hâlâ kapalıysa hemen başlar.</summary>
        void CloseWizard()
        {
            StartBridge();
            if (!_settings.WizardDone) { _settings.WizardDone = true; _settings.Save(); }
            Wiz.Visibility = Visibility.Collapsed;
            TopBar.Visibility = Visibility.Visible;
            Pages.Visibility = Visibility.Visible;
            TabHome.IsChecked = true;
            _collapse.Start();
            _ = AskWeatherLocationAsync(); // yeni kullanıcı: sihirbazdan sonra bir kez
        }

        void WizGo(int step)
        {
            // Sunucu Ağ türü adımından ileri geçilince başlar: ağ hâlâ Ortak iken başlarsa (kurallarımız sadece Özel/Etki alanı)
            // Windows kendi izin penceresini sihirbazın üstüne açar. Firewall adımında Atla ve × hemen başlatır.
            if (step > WizNet) StartBridge();
            _wizStep = Math.Clamp(step, 0, WizLast);
            UIElement[] pages = { WizP0, WizP1, WizP2, WizP3, WizP4, WizP5, WizP6 };
            for (int i = 0; i < pages.Length; i++) pages[i].Visibility = i == _wizStep ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < WizDots.Children.Count; i++)
                ((Ellipse)WizDots.Children[i]).SetResourceReference(Shape.FillProperty, i == _wizStep ? "Accent" : i < _wizStep ? "AccentStrong" : "BtnHover");

            WizTitle.Text = WizTitles[_wizStep];
            WizStepNo.Text = _wizStep == 0 || _wizStep == WizLast ? "" : $"{_wizStep}/{WizLast - 1}";
            WizBack.Visibility = _wizStep == 0 ? Visibility.Hidden : Visibility.Visible;
            WizSkip.Visibility = _wizStep == 0 || _wizStep == WizLast ? Visibility.Collapsed : Visibility.Visible;
            WizNext.Content = _wizStep == 0 ? "Başla" : _wizStep == WizLast ? "Bitir" : "İleri";

            if (_wizStep == WizFw) _ = WizFwCheckAsync();
            else if (_wizStep == WizNet) _ = WizNetCheckAsync();
            else if (_wizStep == WizInboxStep) WizInbox.Text = _settings.InboxPath;
            else if (_wizStep == WizPair) WizTick();
            else if (_wizStep == WizLast)
                WizDoneHead.Text = _wizPairedName != null ? "Hazır: " + _wizPairedName + " eşleşti" :
                    _bridge.Snapshot().Count > 0 ? "Hazır" : "Hazır (henüz cihaz eşleşmedi)";
        }

        void Wiz_Next(object s, RoutedEventArgs e)
        {
            if (_wizStep == WizStart) Startup.Set(WizStartup.IsChecked == true);
            if (_wizStep == WizLast) { CloseWizard(); return; }
            WizGo(_wizStep + 1);
        }

        /// <summary>Atla: bu adımda hiçbir şey değiştirmeden geç.</summary>
        void Wiz_Skip(object s, RoutedEventArgs e)
        {
            if (_wizStep == WizFw) StartBridge(); // Firewall'ı istemeyen beklemesin; Windows penceresi onun yerine geçer
            WizGo(_wizStep + 1);
        }
        void Wiz_Back(object s, RoutedEventArgs e) => WizGo(_wizStep - 1);
        void Wiz_Close(object s, RoutedEventArgs e) => CloseWizard();

        void WizSetBusy(bool b)
        {
            _wizBusy = b;
            WizFwBtn.IsEnabled = WizNetBtn.IsEnabled = WizFwRecheck.IsEnabled = !b;
        }

        // ---------------- Firewall ----------------
        void Wiz_FwCheck(object s, RoutedEventArgs e) => _ = WizFwCheckAsync();

        async Task WizFwCheckAsync(string after = null)
        {
            if (_wizBusy) return;
            WizSetBusy(true);
            WizFwState.Text = "Kontrol ediliyor...";
            WizFwState.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            WizFwText.Text = "";
            WizFwBtn.Visibility = Visibility.Collapsed;
            var st = await Task.Run(NetSetup.CheckFirewall);
            WizSetBusy(false);
            if (_wizStep != WizFw) return;
            string ports = $"TCP {BridgeServer.HttpPort}, UDP {BridgeServer.UdpPort}";
            _wizFwOk = st.Ok;
            if (st.Error != null)
            {
                WizFwState.Text = "Güvenlik duvarı okunamadı";
                WizFwText.Text = st.Error + "\nBaşka bir güvenlik programı kullanıyorsan onun ayarlarından Tessa'ya " + ports + " için izin ver. " +
                                 "Yine de 'İzin ver' ile Windows Güvenlik Duvarı kuralını ekleyebilirsin.";
                WizFwBtn.Visibility = Visibility.Visible;
            }
            else if (st.Ok)
            {
                WizFwState.Text = "Tamam: bağlantı izni var";
                WizFwState.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                WizFwText.Text = st.FirewallOff
                    ? "Windows Güvenlik Duvarı özel ağlarda kapalı, ayrıca izin gerekmiyor."
                    : "Cihazlarının bu PC'ye bağlanması için gereken kurallar hazır (" + ports + ", özel ağlar).";
            }
            else
            {
                WizFwState.Text = "İzin gerekiyor";
                WizFwText.Text = "Cihazlarının bu PC'yi bulup dosya gönderebilmesi için Windows Güvenlik Duvarı'nda izin gerekiyor (" + ports + ", " +
                                 "sadece Özel ve Etki alanı ağları). 'İzin ver'e basınca Windows yönetici onayı (UAC) isteyecek: Evet de." +
                                 (st.AppBlocked ? "\nDaha önce Windows'un sorduğu pencerede Tessa'ya izin verilmemiş; bu engel de kaldırılacak." : "");
                WizFwBtn.Visibility = Visibility.Visible;
            }
            if (after != null) WizFwText.Text = after + "\n" + WizFwText.Text;
        }

        async void Wiz_FwFix(object s, RoutedEventArgs e)
        {
            if (_wizBusy) return;
            WizSetBusy(true);
            WizFwState.Text = "Windows onayı bekleniyor...";
            var (res, err) = await NetSetup.FixFirewallAsync();
            WizSetBusy(false);
            if (res == NetSetup.Elev.Cancelled)
            {
                WizFwState.Text = "İzin verilmedi";
                WizFwState.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                WizFwText.Text = "Tessa açık kalır ama cihazların bu PC'yi bulamaz ve dosya gönderemez (PC'den cihaza gönderme de çalışmaz). " +
                                 "İleri ile devam edebilirsin; istediğin zaman Ayarlar > Kurulum sihirbazını yeniden aç ile tekrar deneyebilirsin.";
                return;
            }
            await WizFwCheckAsync(res == NetSetup.Elev.Failed ? "Kural eklenemedi: " + err : null);
        }

        // ---------------- Ağ profili ----------------
        void Wiz_NetCheck(object s, RoutedEventArgs e) => _ = WizNetCheckAsync();

        async Task WizNetCheckAsync(string after = null)
        {
            if (_wizBusy) return;
            WizSetBusy(true);
            WizNetState.Text = "Kontrol ediliyor...";
            WizNetState.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            WizNetText.Text = "";
            WizNetBtn.Visibility = Visibility.Collapsed;
            List<NetSetup.NetInfo> nets = null;
            string err = null;
            try { nets = await Task.Run(NetSetup.Networks); } catch (Exception ex) { err = ex.Message; }
            WizSetBusy(false);
            if (_wizStep != WizNet) return;

            _wizPublic.Clear();
            if (err != null)
            {
                WizNetState.Text = "Ağ türü okunamadı";
                WizNetText.Text = err;
            }
            else if (nets.Count == 0)
            {
                WizNetState.Text = "Bir ağa bağlı değilsin";
                WizNetText.Text = "Cihazınla aynı Wi-Fi'a (ya da cihazının hotspot'una) bağlanınca 'Tekrar kontrol et'e bas. " +
                                  "Bu adımı sonra Ayarlar > Kurulum sihirbazını yeniden aç ile de yapabilirsin.";
            }
            else
            {
                var pub = nets.Where(n => n.Category == 0).ToList();
                _wizPublic.AddRange(pub.Select(n => n.Index));
                string names = string.Join(", ", (pub.Count > 0 ? pub : nets).Select(n => "'" + n.Name + "'").Distinct());
                _wizNetOk = pub.Count == 0;
                if (_wizNetOk)
                {
                    WizNetState.Text = "Tamam: " + names + (nets.All(n => n.Category == 2) ? " bir etki alanı ağı" : " Özel ağ");
                    WizNetState.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                    WizNetText.Text = "Bu ağda cihazların PC'yi bulabilir.";
                    if (_wizFwOk) StartBridge(); // izin var ve ağ Özel: Windows penceresi çıkmaz, beklemeye gerek yok
                }
                else
                {
                    WizNetState.Text = names + " Ortak ağ olarak ayarlı";
                    WizNetText.Text = "Windows, Ortak ağlarda başka cihazların bu PC'ye bağlanmasını engeller (mobil hotspot'ta sık olur). " +
                                      "Kendi evinin ya da kendi cihazının hotspot'uysa 'Özel yap'a bas; Windows yönetici onayı (UAC) isteyecek. " +
                                      "Kafe, okul gibi herkese açık ağlarda Ortak kalması daha güvenli.";
                    WizNetBtn.Visibility = Visibility.Visible;
                }
            }
            if (after != null) WizNetText.Text = after + "\n" + WizNetText.Text;
        }

        async void Wiz_NetFix(object s, RoutedEventArgs e)
        {
            if (_wizBusy || _wizPublic.Count == 0) return;
            WizSetBusy(true);
            WizNetState.Text = "Windows onayı bekleniyor...";
            var (res, err) = await NetSetup.MakePrivateAsync(_wizPublic.ToList());
            WizSetBusy(false);
            if (res == NetSetup.Elev.Cancelled)
            {
                WizNetState.Text = "Ağ Ortak kaldı";
                WizNetText.Text = "Bu ağda cihazların PC'yi bulamayabilir. Evdeki ağın Özel ise orada sorun olmaz. İleri ile devam edebilirsin.";
                return;
            }
            await WizNetCheckAsync(res == NetSetup.Elev.Failed ? "Değiştirilemedi: " + err : null);
        }

        // ---------------- Klasör ----------------
        void Wiz_Inbox(object s, RoutedEventArgs e)
        {
            Inbox_Choose(s, e);
            WizInbox.Text = _settings.InboxPath;
        }

        // ---------------- Eşleşme ----------------
        void WizTick()
        {
            if (_wizStep != WizPair) return;
            var code = _bridge.PairCode ?? "";
            var c = code.Length == 6 ? code[..3] + " " + code[3..] : (_bridgeErr != null ? "------" : "...");
            if (WizCode.Text != c) WizCode.Text = c;
            var fp = _bridge.FingerprintShort;
            if (WizFp.Text != fp) WizFp.Text = fp;
            var st = _bridgeErr != null ? "Sunucu açılamadı: " + _bridgeErr : "Cihaz bekleniyor... (PC: " + BridgeServer.LocalIps() + ")";
            if (WizPairState.Text != st) WizPairState.Text = st;
        }

        void WizOnPaired()
        {
            if (!WizOpen) return;
            var snap = _bridge.Snapshot();
            if (snap.Count <= _wizDevCount) return;
            _wizDevCount = snap.Count;
            _wizPairedName = snap[^1].Name;
            if (_wizStep == WizPair) WizGo(WizLast);
        }

        void Wiz_ApkLink(object s, RoutedEventArgs e) => OpenPath(ApkUrl);

        void Wiz_CopyLink(object s, RoutedEventArgs e)
        {
            try { Clipboard.SetText(ApkUrl); WizPairState.Text = "Link kopyalandı"; }
            catch { WizPairState.Text = "Kopyalanamadı"; }
        }
    }
}
