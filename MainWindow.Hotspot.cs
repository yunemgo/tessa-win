using System.Windows;
using System.Windows.Controls;

namespace Tessa
{
    /// <summary>
    /// Ana sekmedeki "Paylaşım" satırı: Windows Mobil etkin noktayı açar/kapatır, bağlı cihaz sayısını gösterir,
    /// (i) kutusunda ağ adı ve şifre (gizli, göz ile görünür, kopyalanabilir). Açılınca Tessa'nın bu ağda çalışması
    /// için gereken firewall kuralı yoksa bir kez izin ister (Hotspot.FixFirewallAsync, UAC).
    /// </summary>
    public partial class MainWindow
    {
        bool _hotBusy, _hotOn, _hotFwAsked, _hotShowPass;
        string _hotPass = "", _hotErr;
        DateTime _hotErrUntil;

        async Task RefreshHotspotAsync()
        {
            if (_hotBusy) return;
            var st = await Task.Run(Hotspot.Read);
            if (_hotBusy) return;
            _hotOn = st.On;
            HotToggle.IsChecked = st.On || st.Busy;
            string txt = st.Busy ? "Değiştiriliyor..." : !st.On ? "Kapalı"
                : st.Clients == 0 ? "Açık · bağlı cihaz yok" : $"Açık · {st.Clients} cihaz bağlı";
            if (_hotErr != null && DateTime.Now < _hotErrUntil) txt = "Açılamadı";
            HotText.Text = txt;
            HotBtn.ToolTip = _hotErr != null && DateTime.Now < _hotErrUntil ? _hotErr : "Mobil etkin nokta ayarlarını aç";
        }

        async void HotToggle_Click(object s, RoutedEventArgs e)
        {
            if (_hotBusy) return;
            bool on = HotToggle.IsChecked == true;
            _hotBusy = true;
            HotToggle.IsEnabled = false;
            HotText.Text = on ? "Açılıyor..." : "Kapatılıyor...";
            string err;
            try { err = await Hotspot.SetAsync(on); }
            finally { _hotBusy = false; HotToggle.IsEnabled = true; }

            if (err != null)
            {
                _hotErr = err;
                _hotErrUntil = DateTime.Now.AddSeconds(8);
                await RefreshHotspotAsync();
                ShowHotPop(err);
                return;
            }
            _hotErr = null;
            // Açılış birkaç saniye "geçişte" kalabilir: durum oturana kadar birkaç kez bak
            for (int i = 0; i < 6; i++)
            {
                await RefreshHotspotAsync();
                if (_hotOn == on) break;
                await Task.Delay(700);
            }
            if (on && _hotOn) await CheckHotspotFirewallAsync(ask: true);
        }

        /// <summary>Kural yoksa adada bir kez (oturum başına) sorar, "İzin ver" denirse UAC ile ekler.</summary>
        async Task CheckHotspotFirewallAsync(bool ask)
        {
            string ip = Hotspot.HostIp();
            bool ok = await Task.Run(() => Hotspot.FirewallOk(ip));
            if (ok || !ask || _hotFwAsked) return;
            _hotFwAsked = true;
            if (await AskAsync("Cihazların bu ağda Tessa'ya bağlanabilmesi için bir kez yönetici izni gerekiyor.", "İzin ver", "Sonra"))
                await FixHotspotFirewallAsync(ip);
        }

        async Task FixHotspotFirewallAsync(string ip)
        {
            var (res, err) = await Hotspot.FixFirewallAsync(ip);
            if (res == NetSetup.Elev.Ok) Flash("İzin verildi", 3);
            else if (res == NetSetup.Elev.Failed) { _hotErr = "İzin eklenemedi: " + err; _hotErrUntil = DateTime.Now.AddSeconds(8); ShowHotPop(_hotErr); }
            if (HotPop.IsOpen) await FillHotFwAsync();
        }

        async Task FillHotFwAsync()
        {
            string ip = Hotspot.HostIp();
            bool ok = await Task.Run(() => Hotspot.FirewallOk(ip));
            HotFwText.Text = ok ? "Bu ağa bağlanan cihazlar Tessa'yı kullanabilir."
                                : "Cihazların bu ağda Tessa'ya bağlanabilmesi için bir kez yönetici izni gerekiyor.";
            HotFwBtn.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        }

        void HotInfo_Click(object s, RoutedEventArgs e)
        {
            e.Handled = true; // (i) satır düğmesinin içinde: Click yukarı çıkıp ayarlar sayfasını açmasın
            ShowHotPop(null);
        }

        async void ShowHotPop(string error)
        {
            HotErr.Text = error ?? "";
            HotErr.Visibility = string.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;
            var cfg = await Task.Run(Hotspot.Config);
            HotSsid.Text = cfg?.Ssid ?? "Okunamadı";
            _hotPass = cfg?.Pass ?? "";
            _hotShowPass = false;
            ShowHotPass();
            HotFwText.Text = "";
            HotFwBtn.Visibility = Visibility.Collapsed;
            HotPop.IsOpen = true;
            await FillHotFwAsync();
        }

        void ShowHotPass()
        {
            HotPass.Text = _hotPass.Length == 0 ? "-" : _hotShowPass ? _hotPass : new string('•', Math.Min(_hotPass.Length, 12));
            HotEyeBtn.Content = _hotShowPass ? "" : "";
            HotEyeBtn.ToolTip = _hotShowPass ? "Şifreyi gizle" : "Şifreyi göster";
        }

        void HotEye_Click(object s, RoutedEventArgs e) { _hotShowPass = !_hotShowPass; ShowHotPass(); }

        void HotCopySsid(object s, RoutedEventArgs e) => CopyHot(HotSsid.Text, "Ağ adı kopyalandı");
        void HotCopyPass(object s, RoutedEventArgs e) => CopyHot(_hotPass, "Şifre kopyalandı");

        void CopyHot(string text, string msg)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text); HotFwText.Text = msg; } catch { }
            _ = Task.Delay(2000).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(async () => { if (HotPop.IsOpen) await FillHotFwAsync(); })));
        }

        async void HotFw_Click(object s, RoutedEventArgs e) => await FixHotspotFirewallAsync(Hotspot.HostIp());

        void HotRow_Click(object s, RoutedEventArgs e)
        {
            HotPop.IsOpen = false;
            OpenSettingsPage("ms-settings:network-mobilehotspot");
        }
    }
}
