using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Tessa
{
    /// <summary>
    /// Hava durumu ve kapalı adadaki pil:
    ///  - Kapalı ada: medya çalmıyorken ve solda durum yokken solda hava (simge + sıcaklık); pil her zaman sağda.
    ///    Ada genişliği içeriğe göre 188-240 px (UpdateCompactSides). Medya modunda çubuklar pilin soluna kadar ortalanır.
    ///  - Açık ada: üst çubukta özet, tıklayınca PageWeather (şimdi, saatlik, 7 gün).
    ///  - Veri 30 dk'da bir; ada açılınca 30 dk'dan eskiyse yenilenir. "Konumumu kullan" seçiliyse konum her güncellemede alınır.
    /// </summary>
    public partial class MainWindow
    {
        const double CompactMinW = 188, CompactMaxW = 240;
        /// <summary>Kapalı adada ikincil öğelerin (hava, pil, odak süresi; müzikte saat) opaklığı.</summary>
        const double SecOpacity = 0.7;
        static readonly TimeSpan WxMaxAge = TimeSpan.FromMinutes(30);

        double _cw = CompactMinW;
        double CW => _cw;

        Weather.Data _wx;
        bool _wxFailed, _wxBusy, _wxPageOpen;
        DateTime _wxLastTry = DateTime.MinValue;
        readonly DispatcherTimer _wxTimer = new DispatcherTimer { Interval = WxMaxAge };
        readonly DispatcherTimer _wxSearchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        int _wxSearchSeq;

        // ---------------- Başlangıç ----------------
        void InitWeather()
        {
            _wx = Weather.LoadCache();
            ApplyWeather();
            _wxTimer.Tick += (s, e) => _ = RefreshWeatherAsync(force: true);
            _wxTimer.Start();
            _wxSearchDebounce.Tick += async (s, e) => { _wxSearchDebounce.Stop(); await SearchCityAsync(); };
            _ = RefreshWeatherAsync(force: false);
            if (!_settings.NeedsWizard && !DevMode.Shot) _ = AskWeatherLocationAsync();
        }

        bool WxHasPlace => _settings.WeatherUseLocation || (_settings.WeatherLat.HasValue && _settings.WeatherLon.HasValue);

        /// <summary>İlk açılışta (ya da sihirbazdan sonra) bir kez: konum mu, şehir mi?</summary>
        async Task AskWeatherLocationAsync()
        {
            if (_settings.WeatherAsked || !_settings.WeatherOn) return;
            if (WxHasPlace) { _settings.WeatherAsked = true; _settings.Save(); return; }
            _settings.WeatherAsked = true;
            _settings.Save();
            await Task.Delay(2500); // "Tessa açıldı" duyurusu bitsin
            if (await AskAsync("Hava durumu için konumun kullanılsın mı?", "Konumumu kullan", "Şehir seç"))
                await UseLocationAsync();
            else OpenWeatherSettings(focusSearch: true);
        }

        // ---------------- Güncelleme ----------------
        async Task RefreshWeatherAsync(bool force)
        {
            if (!_settings.WeatherOn || _wxBusy || !WxHasPlace) return;
            var now = DateTime.Now;
            if (!force && _wx != null && !_wxFailed && now - _wx.Fetched < WxMaxAge) return;
            if (!force && _wxFailed && now - _wxLastTry < TimeSpan.FromMinutes(2)) return; // internet yokken sık deneme
            _wxBusy = true;
            _wxLastTry = now;
            try
            {
                double? lat = _settings.WeatherLat, lon = _settings.WeatherLon;
                string city = _settings.WeatherCity;
                if (_settings.WeatherUseLocation)
                {
                    var (res, la, lo) = await Weather.LocateAsync();
                    if (res == Weather.LocResult.Ok)
                    {
                        lat = la; lon = lo;
                        city = await CityForAsync(la, lo);
                        _settings.WeatherLat = la; _settings.WeatherLon = lo; _settings.WeatherCity = city;
                        _settings.Save();
                    }
                    // konum alınamadıysa son bilinen konumla devam
                }
                if (!lat.HasValue || !lon.HasValue) return;
                _wx = await Weather.FetchAsync(lat.Value, lon.Value, city ?? "Konumum");
                _wxFailed = false;
            }
            catch { _wxFailed = true; }
            finally { _wxBusy = false; }
            ApplyWeather();
        }

        /// <summary>Konumun adı: önbellekteki ad, konum ~5 km'den az değiştiyse; değilse Nominatim, olmazsa "Konumum".</summary>
        async Task<string> CityForAsync(double lat, double lon)
        {
            if (_settings.WeatherRevLat.HasValue && _settings.WeatherRevLon.HasValue && !string.IsNullOrEmpty(_settings.WeatherRevName)
                && Weather.Km(lat, lon, _settings.WeatherRevLat.Value, _settings.WeatherRevLon.Value) <= 5)
                return _settings.WeatherRevName;
            var name = await Weather.ReverseAsync(lat, lon);
            if (string.IsNullOrEmpty(name)) return "Konumum";
            _settings.WeatherRevLat = lat; _settings.WeatherRevLon = lon; _settings.WeatherRevName = name;
            return name;
        }

        /// <summary>Ada açılınca: son veri 30 dk'dan eskiyse yenile.</summary>
        void WeatherOnExpand() => _ = RefreshWeatherAsync(force: false);

        // ---------------- Gösterim ----------------
        Weather.DayF WxToday() => _wx?.Days.FirstOrDefault(d => d.Date.Date == DateTime.Today) ?? _wx?.Days.FirstOrDefault();

        void ApplyWeather()
        {
            bool on = _settings.WeatherOn;
            bool has = on && _wx != null;

            // Üst çubuk özeti
            WxSummary.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (has)
            {
                var t = WxToday();
                WxSumIcon.Text = Weather.Icon(_wx.Code, _wx.Day);
                WxSumCity.Text = Weather.PlaceName(_wx.City);
                WxSumText.Text = " · " + Weather.Describe(_wx.Code) + " · " + Weather.Deg(_wx.Temp) +
                                 (t != null ? " · " + Weather.HiLo(t.Max, t.Min) : "");
                WxSummary.ToolTip = "Hava durumu: ayrıntılar için tıkla\nSon güncelleme " + _wx.Fetched.ToString("HH:mm") +
                                    (_wxFailed ? " (internete bağlanılamadı)" : "");
                WxSumCity.ToolTip = Weather.PlaceName(_wx.City);
            }
            else if (on)
            {
                WxSumIcon.Text = "☁";
                WxSumCity.Text = "";
                WxSumText.Text = WxHasPlace ? (_wxFailed ? "Hava durumu alınamadı" : "Hava durumu yükleniyor...") : "Hava durumu: konum seç";
                WxSummary.ToolTip = WxHasPlace ? null : "Ayarlar'da şehir seç ya da konumunu kullan";
            }

            // Kapalı ada
            if (has)
            {
                WxMiniIcon.Text = Weather.Icon(_wx.Code, _wx.Day);
                WxMiniTemp.Text = Weather.Deg(_wx.Temp);
            }
            if (_wxPageOpen) FillWeatherPage();
            if (PageSettings.Visibility == Visibility.Visible) UpdateWxSettings();
            UpdateCompactSides();
        }

        // ---------------- Kapalı ada: hava + pil + genişlik ----------------
        bool _batKnown;
        DateTime _batRead = DateTime.MinValue;

        void ReadBatteryMini()
        {
            if (DateTime.Now - _batRead < TimeSpan.FromSeconds(5)) return;
            _batRead = DateTime.Now;
            _batKnown = false;
            if (!GetSystemPowerStatus(out var p) || (p.Flag & 128) != 0 || p.Percent == 255) { BatMini.Visibility = Visibility.Collapsed; return; }
            _batKnown = true;
            // Test (TESSA_DEV_SHOT): TESSA_DEV_BAT=45c (şarjda %45) ya da 15 (pilde %15)
            var fakeBat = DevMode.Shot ? Environment.GetEnvironmentVariable("TESSA_DEV_BAT") : null;
            if (!string.IsNullOrEmpty(fakeBat) && byte.TryParse(fakeBat.TrimEnd('c'), out var fb))
            {
                p.Percent = fb;
                p.Flag = (byte)(fakeBat.EndsWith("c") ? 8 : 0);
                p.AC = (byte)(fakeBat.EndsWith("c") ? 1 : 0);
            }
            bool charging = (p.Flag & 8) != 0;
            int pct = Math.Clamp((int)p.Percent, 0, 100);
            int lvl = (int)Math.Round(pct / 10.0);
            BatMiniIcon.Text = lvl >= 10 ? "" : ((char)(0xE850 + lvl)).ToString();
            BatMiniPct.Text = pct.ToString(); // simge zaten pil olduğunu gösteriyor
            BatMiniBolt.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
            bool low = !charging && p.AC != 1 && pct <= 20;
            if (low) { BatMiniIcon.Foreground = Brushes.IndianRed; BatMiniPct.Foreground = Brushes.IndianRed; BatMini.Opacity = 1; } // uyarı tam opak
            else { BatMiniIcon.ClearValue(TextBlock.ForegroundProperty); BatMiniPct.ClearValue(TextBlock.ForegroundProperty); BatMini.Opacity = SecOpacity; }
            BatMini.ToolTip = "Pil %" + pct + (charging ? " · Şarj oluyor" : p.AC == 1 ? " · Fişte" : "");
            BatMini.Visibility = Visibility.Visible;
        }

        bool StatusShown => Spin.Visibility == Visibility.Visible || DoneIcon.Visibility == Visibility.Visible
                            || !string.IsNullOrEmpty(CompactStatus.Text);

        static double W(FrameworkElement e)
        {
            if (e.Visibility == Visibility.Collapsed) return 0;
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Max(0, e.DesiredSize.Width - e.Margin.Left - e.Margin.Right); // pay (margin) sayılmasın
        }

        /// <summary>
        /// Kapalı adanın yan öğeleri ve genişliği. Saat ortada kalır: gereken genişlik = 2 × (en geniş yan) + orta + boşluklar.
        /// Hiçbir yan öğe yoksa eski 188 px. Yaklaşma/duyuru ve açık adada genişliğe dokunulmaz (sonraki tikte uygulanır).
        /// </summary>
        void UpdateCompactSides()
        {
            if (Compact == null) return;
            ReadBatteryMini();
            bool status = StatusShown;
            bool wx = _settings.WeatherOn && _wx != null && !_mediaMode && !status;
            WxMini.Visibility = wx ? Visibility.Visible : Visibility.Collapsed;

            double bat = _batKnown ? W(BatMini) : 0;
            double bars = Bars.Visibility == Visibility.Visible ? W(Bars) : 0;
            // Çubuklar pilin solunda dursun (sağ kenarda pil var)
            var m = new Thickness(0, 0, bat > 0 ? bat + 8 : 0, 0);
            if (Bars.Margin != m) Bars.Margin = m;

            const double gap = 10, pad = 24;
            double need;
            if (_mediaMode) need = pad + 2 * Math.Max(W(CompactClock) * Look.SecRatio, bat + gap) + bars + 2 * gap;
            else
            {
                double left = status ? W((FrameworkElement)CompactStatus.Parent) : wx ? W(WxMini) : 0;
                double right = bat + (bars > 0 ? bars + 8 : 0);
                need = left == 0 && right == 0 ? CompactMinW : pad + 2 * (Math.Max(left, right) + gap) + W(CompactClock);
            }
            double target = Math.Clamp(Math.Ceiling(need / 4) * 4, CompactMinW, CompactMaxW);
            if (Math.Abs(target - _cw) < 1) return;
            _cw = target;
            if (_expanded || _announcing) return; // kapanışta/duyuru bitince CW ile animasyon zaten yapılır
            Animate(_cw, CH, 220, new CubicEase { EasingMode = EasingMode.EaseOut });
        }

        // ---------------- Hava paneli ----------------
        void WxSummary_Click(object s, RoutedEventArgs e)
        {
            if (!WxHasPlace) { OpenWeatherSettings(focusSearch: true); return; }
            ShowWeatherPage(true);
            _ = RefreshWeatherAsync(force: false);
        }

        void WxClose_Click(object s, RoutedEventArgs e) => ShowWeatherPage(false);

        void ShowWeatherPage(bool open)
        {
            if (open)
            {
                _wxPageOpen = true;
                // Sekmelerin hiçbiri seçili değil: hangisine tıklanırsa Tab_Checked paneli kapatır
                TabHome.IsChecked = TabShelf.IsChecked = TabTimer.IsChecked = TabSettings.IsChecked = false;
                PageHome.Visibility = PageShelf.Visibility = PageTimer.Visibility = PageSettings.Visibility = Visibility.Collapsed;
                PageWeather.Visibility = Visibility.Visible;
                FillWeatherPage();
            }
            else
            {
                _wxPageOpen = false;
                PageWeather.Visibility = Visibility.Collapsed;
                if (TabHome.IsChecked != true) TabHome.IsChecked = true;
                else Tab_Checked(null, null);
            }
        }

        TextBlock Tb(string text, string size, bool bold = false, bool sub = false, string font = null)
        {
            var t = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
            t.SetResourceReference(TextBlock.FontSizeProperty, size);
            if (bold) t.FontWeight = FontWeights.SemiBold;
            if (sub) t.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            if (font != null) t.FontFamily = new FontFamily(font);
            return t;
        }

        void FillWeatherPage()
        {
            if (_wx == null)
            {
                WxNowIcon.Text = "☁"; WxNowTemp.Text = "--";
                WxNowDesc.Text = WxHasPlace ? "Yükleniyor..." : "Konum seçilmedi";
                WxNowCity.Text = ""; WxHours.Children.Clear(); WxDays.Children.Clear();
                WxFeels.Text = WxHum.Text = WxUv.Text = WxWind.Text = WxRise.Text = WxSet.Text = "-";
                WxFooter.Text = "Veri: Open-Meteo";
                return;
            }
            var t = WxToday();
            WxNowIcon.Text = Weather.Icon(_wx.Code, _wx.Day);
            WxNowTemp.Text = Weather.Deg(_wx.Temp);
            WxNowDesc.Text = Weather.Describe(_wx.Code);
            WxNowCity.Text = Weather.PlaceName(_wx.City) + (t != null ? " · " + Weather.HiLo(t.Max, t.Min) : "");
            WxFeels.Text = Weather.Deg(_wx.Feels);
            WxHum.Text = "%" + _wx.Humidity;
            double uv = _wx.Day ? _wx.Uv : (t?.Uv ?? 0);
            WxUv.Text = Math.Round(uv).ToString("0") + (_wx.Day ? "" : " (en yüksek)");
            WxWind.Text = Math.Round(_wx.Wind) + " km/s";
            WxRise.Text = t?.Sunrise.ToString("HH:mm") ?? "-";
            WxSet.Text = t?.Sunset.ToString("HH:mm") ?? "-";

            // Saatlik: şimdiki saatten 24 saat
            WxHours.Children.Clear();
            var from = DateTime.Now.Date.AddHours(DateTime.Now.Hour);
            bool first = true;
            foreach (var h in _wx.Hours.Where(x => x.Time >= from).Take(24))
            {
                var sp = new StackPanel { Width = 50 };
                sp.Children.Add(Tb(first ? "Şimdi" : h.Time.ToString("HH"), "F10", sub: true));
                var ic = Tb(Weather.Icon(h.Code, h.Day), "F13", font: "Segoe UI Symbol"); ic.Margin = new Thickness(0, 2, 0, 1);
                sp.Children.Add(ic);
                sp.Children.Add(Tb(Weather.Deg(h.Temp), "F12", bold: true));
                var rain = Tb("%" + h.Rain, "F10"); rain.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                sp.Children.Add(rain);
                sp.Children.Add(Tb(Math.Round(h.Wind) + " km/s", "F10", sub: true));
                sp.ToolTip = $"{h.Time:HH:mm} · {Weather.Describe(h.Code)} · yağış olasılığı %{h.Rain} · rüzgâr {Math.Round(h.Wind)} km/s";
                WxHours.Children.Add(sp);
                first = false;
            }
            if (WxHours.Children.Count == 0) WxHours.Children.Add(Tb("Saatlik veri eski; internete bağlanınca yenilenir", "F11", sub: true));

            // 7 gün
            WxDays.Children.Clear();
            foreach (var d in _wx.Days.Where(x => x.Date.Date >= DateTime.Today).Take(7))
            {
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Tb(Weather.DayName(d.Date), "F11", bold: d.Date.Date == DateTime.Today, sub: d.Date.Date != DateTime.Today));
                var ic = Tb(Weather.Icon(d.Code), "F13", font: "Segoe UI Symbol"); ic.Margin = new Thickness(0, 2, 0, 1);
                sp.Children.Add(ic);
                var mm = Tb("", "F12");
                mm.Inlines.Add(new System.Windows.Documents.Run("↑" + Weather.Deg(d.Max)) { FontWeight = FontWeights.SemiBold });
                var lo = new System.Windows.Documents.Run(" ↓" + Weather.Deg(d.Min));
                lo.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "SubFg");
                mm.Inlines.Add(lo);
                sp.Children.Add(mm);
                var rain = Tb("%" + d.Rain, "F10"); rain.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                sp.Children.Add(rain);
                sp.ToolTip = $"{d.Date:d MMMM} · {Weather.Describe(d.Code)} · en yüksek {Weather.Deg(d.Max)}, en düşük {Weather.Deg(d.Min)}" +
                             $" · yağış olasılığı %{d.Rain} ({d.RainMm:0.#} mm) · UV {Math.Round(d.Uv)}";
                WxDays.Children.Add(sp);
            }

            WxFooter.Text = "Veri: Open-Meteo · son güncelleme " + _wx.Fetched.ToString("HH:mm") +
                            (_wx.Fetched.Date != DateTime.Today ? " (" + _wx.Fetched.ToString("d MMM") + ")" : "") +
                            (_wxFailed ? " · internete bağlanılamadı, son veri gösteriliyor" : "") +
                            (_settings.WeatherUseLocation ? " · Konum adı: © OpenStreetMap katkıcıları" : "");
        }

        void WxHourScroll_Wheel(object s, MouseWheelEventArgs e)
        {
            WxHourScroll.ScrollToHorizontalOffset(WxHourScroll.HorizontalOffset - e.Delta / 2.0);
            e.Handled = true;
        }

        // ---------------- Ayarlar ----------------
        void UpdateWxSettings()
        {
            WxOnCheck.IsChecked = _settings.WeatherOn;
            WxSettingsBody.IsEnabled = _settings.WeatherOn;
            WxSettingsBody.Opacity = _settings.WeatherOn ? 1 : 0.5;
            WxLocText.Text = _settings.WeatherUseLocation
                ? "Konum: " + Weather.PlaceName(_settings.WeatherCity) + " (Windows konumu, her güncellemede yenilenir)"
                : _settings.WeatherLat.HasValue ? "Konum: " + Weather.PlaceName(_settings.WeatherCity) : "Konum seçilmedi. Şehir ara ya da konumunu kullan.";
            WxLocBtn.Style = (Style)FindResource(_settings.WeatherUseLocation ? "AccentBtn" : "PillBtn");
        }

        void WxStatus(string msg)
        {
            WxSetStatus.Text = msg ?? "";
            WxSetStatus.Visibility = string.IsNullOrEmpty(msg) ? Visibility.Collapsed : Visibility.Visible;
        }

        void OpenWeatherSettings(bool focusSearch)
        {
            ShowIfHidden();
            Expand();
            TabSettings.IsChecked = true;
            UpdateWxSettings();
            if (!focusSearch) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                WxSearch.BringIntoView();
                Activate();
                WxSearch.Focus();
                Keyboard.Focus(WxSearch);
            }), DispatcherPriority.Loaded);
        }

        void WxOn_Click(object s, RoutedEventArgs e)
        {
            _settings.WeatherOn = WxOnCheck.IsChecked == true;
            _settings.Save();
            UpdateWxSettings();
            ApplyWeather();
            if (_settings.WeatherOn) _ = RefreshWeatherAsync(force: false);
        }

        async void WxUseLoc_Click(object s, RoutedEventArgs e) => await UseLocationAsync();

        async Task UseLocationAsync()
        {
            WxStatus("Konum alınıyor...");
            var (res, lat, lon) = await Weather.LocateAsync();
            if (res != Weather.LocResult.Ok)
            {
                WxStatus(res == Weather.LocResult.Denied
                    ? "Windows konum izni yok ya da konum kapalı. Şehir arayarak seçebilirsin."
                    : "Konum alınamadı. Şehir arayarak seçebilirsin.");
                Note("Konum alınamadı, şehir seç");
                OpenWeatherSettings(focusSearch: true);
                return;
            }
            string city = await CityForAsync(lat, lon);
            _settings.WeatherUseLocation = true;
            _settings.WeatherLat = lat; _settings.WeatherLon = lon; _settings.WeatherCity = city;
            _settings.Save();
            WxStatus(null);
            UpdateWxSettings();
            try { _wx = await Weather.FetchAsync(lat, lon, city); _wxFailed = false; }
            catch { _wxFailed = true; }
            ApplyWeather();
        }

        void WxSearch_TextChanged(object s, TextChangedEventArgs e)
        {
            _wxSearchDebounce.Stop();
            WxSearchHint.Visibility = WxSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (WxSearch.Text.Trim().Length >= 2) _wxSearchDebounce.Start();
            else { WxResults.Children.Clear(); WxStatus(null); }
        }

        async void WxSearch_KeyDown(object s, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            _wxSearchDebounce.Stop();
            await SearchCityAsync();
            if (WxResults.Children.Count > 0 && WxResults.Children[0] is Button b) b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        async Task SearchCityAsync()
        {
            var q = WxSearch.Text.Trim();
            if (q.Length < 2) return;
            int seq = ++_wxSearchSeq;
            List<Weather.Place> list;
            try { list = await Weather.SearchAsync(q); }
            catch { if (seq == _wxSearchSeq) WxStatus("Arama yapılamadı (internet bağlantısını kontrol et)."); return; }
            if (seq != _wxSearchSeq) return; // daha yeni bir arama var
            WxResults.Children.Clear();
            WxStatus(list.Count == 0 ? "Sonuç bulunamadı." : null);
            foreach (var p in list.GroupBy(x => x.Label).Select(g => g.First())) // aynı adlı sonuçlar bir kez
            {
                var place = p;
                var tb = new TextBlock { Text = p.Label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 2) };
                tb.SetResourceReference(TextBlock.FontSizeProperty, "F11");
                var b = new Button { Content = tb, Style = (Style)FindResource("FlatRow"), HorizontalContentAlignment = HorizontalAlignment.Left };
                b.Click += async (a, ev) => await PickCityAsync(place);
                System.Windows.Automation.AutomationProperties.SetAutomationId(b, "WxRes" + WxResults.Children.Count);
                WxResults.Children.Add(b);
            }
            if (WxResults.Children.Count > 0) WxResults.BringIntoView(); // sonuçlar kutunun altında, görünsün
        }

        async Task PickCityAsync(Weather.Place p)
        {
            _settings.WeatherUseLocation = false;
            _settings.WeatherCity = p.Name;
            _settings.WeatherLat = p.Lat; _settings.WeatherLon = p.Lon;
            _settings.Save();
            WxSearch.Text = "";
            WxResults.Children.Clear();
            UpdateWxSettings();
            WxStatus("Hava durumu alınıyor...");
            try { _wx = await Weather.FetchAsync(p.Lat, p.Lon, p.Name); _wxFailed = false; WxStatus(null); }
            catch { _wxFailed = true; WxStatus("Hava durumu alınamadı (internet yok olabilir). 30 dakika içinde yeniden denenecek."); }
            ApplyWeather();
        }
    }
}
