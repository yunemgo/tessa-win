using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using Windows.Devices.Geolocation;

namespace Tessa
{
    /// <summary>
    /// Hava durumu: Open-Meteo (anahtarsız) tahmin ve şehir arama, konumdan şehir adı için OpenStreetMap Nominatim
    /// (saniyede en fazla 1 istek, sonuç Settings'te önbellekli, sadece ~5 km'den fazla yer değişince yeniden sorulur).
    /// Son başarılı yanıt weather.json'da tutulur: internet yoksa o gösterilir.
    /// </summary>
    static class Weather
    {
        static readonly HttpClient Http = MakeClient();
        static HttpClient MakeClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            // Nominatim kullanım kuralı: uygulamayı tanıtan bir User-Agent
            c.DefaultRequestHeaders.UserAgent.ParseAdd($"Tessa/{Updater.Current} (github.com/yunemgo/tessa-win)");
            return c;
        }

        static string CachePath => Path.Combine(Settings.Dir, "weather.json");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly CultureInfo Tr = new CultureInfo("tr-TR");

        // ---------------- Veri ----------------
        public class Hour { public DateTime Time; public double Temp; public int Code; public int Rain; public double Wind; public bool Day; }
        public class DayF { public DateTime Date; public double Max, Min; public int Code; public int Rain; public double RainMm; public DateTime Sunrise, Sunset; public double Uv; }
        public class Data
        {
            public DateTime Fetched;   // yerel saat
            public string City;
            public double Temp, Feels, Wind, Uv;
            public int Humidity, Code;
            public bool Day;
            public List<Hour> Hours = new();
            public List<DayF> Days = new();
        }

        class Cache { public DateTime Fetched { get; set; } public string City { get; set; } public string Raw { get; set; } }

        public static Data LoadCache()
        {
            try
            {
                if (!File.Exists(CachePath)) return null;
                var c = JsonSerializer.Deserialize<Cache>(File.ReadAllText(CachePath));
                return c?.Raw == null ? null : Parse(c.Raw, c.City, c.Fetched);
            }
            catch { return null; }
        }

        public static async Task<Data> FetchAsync(double lat, double lon, string city)
        {
            string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString("0.####", Inv) + "&longitude=" + lon.ToString("0.####", Inv) +
                "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,wind_speed_10m,uv_index" +
                "&hourly=temperature_2m,weather_code,precipitation_probability,wind_speed_10m,is_day" +
                "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,precipitation_sum,sunrise,sunset,uv_index_max" +
                "&timezone=auto&forecast_days=7&forecast_hours=25&wind_speed_unit=kmh";
            var raw = await Http.GetStringAsync(url);
            var now = DateTime.Now;
            var d = Parse(raw, city, now);
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                File.WriteAllText(CachePath, JsonSerializer.Serialize(new Cache { Fetched = now, City = city, Raw = raw }));
            }
            catch { }
            return d;
        }

        static DateTime T(JsonElement e) => DateTime.Parse(e.GetString(), Inv);
        static double D(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0;
        static int I(JsonElement e) => e.ValueKind == JsonValueKind.Number ? (int)Math.Round(e.GetDouble()) : 0;

        static Data Parse(string raw, string city, DateTime fetched)
        {
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            var d = new Data { Fetched = fetched, City = city };
            var c = r.GetProperty("current");
            d.Temp = D(c.GetProperty("temperature_2m"));
            d.Feels = D(c.GetProperty("apparent_temperature"));
            d.Humidity = I(c.GetProperty("relative_humidity_2m"));
            d.Code = I(c.GetProperty("weather_code"));
            d.Day = I(c.GetProperty("is_day")) == 1;
            d.Wind = D(c.GetProperty("wind_speed_10m"));
            if (c.TryGetProperty("uv_index", out var uv)) d.Uv = D(uv);

            var h = r.GetProperty("hourly");
            var ht = h.GetProperty("time");
            for (int i = 0; i < ht.GetArrayLength(); i++)
                d.Hours.Add(new Hour
                {
                    Time = T(ht[i]),
                    Temp = D(h.GetProperty("temperature_2m")[i]),
                    Code = I(h.GetProperty("weather_code")[i]),
                    Rain = I(h.GetProperty("precipitation_probability")[i]),
                    Wind = D(h.GetProperty("wind_speed_10m")[i]),
                    Day = I(h.GetProperty("is_day")[i]) == 1,
                });

            var dy = r.GetProperty("daily");
            var dt = dy.GetProperty("time");
            for (int i = 0; i < dt.GetArrayLength(); i++)
                d.Days.Add(new DayF
                {
                    Date = T(dt[i]),
                    Max = D(dy.GetProperty("temperature_2m_max")[i]),
                    Min = D(dy.GetProperty("temperature_2m_min")[i]),
                    Code = I(dy.GetProperty("weather_code")[i]),
                    Rain = I(dy.GetProperty("precipitation_probability_max")[i]),
                    RainMm = D(dy.GetProperty("precipitation_sum")[i]),
                    Sunrise = T(dy.GetProperty("sunrise")[i]),
                    Sunset = T(dy.GetProperty("sunset")[i]),
                    Uv = D(dy.GetProperty("uv_index_max")[i]),
                });
            return d;
        }

        // ---------------- WMO hava kodları ----------------
        public static string Describe(int code) => code switch
        {
            0 => "Açık",
            1 => "Az bulutlu",
            2 => "Parçalı bulutlu",
            3 => "Kapalı",
            45 or 48 => "Sisli",
            51 => "Hafif çisenti",
            53 or 55 => "Çisenti",
            56 or 57 => "Dondurucu çisenti",
            61 => "Hafif yağmur",
            63 => "Yağmurlu",
            65 => "Şiddetli yağmur",
            66 or 67 => "Dondurucu yağmur",
            71 => "Hafif kar",
            73 => "Karlı",
            75 => "Yoğun kar",
            77 => "Kar taneleri",
            80 => "Hafif sağanak",
            81 => "Sağanak",
            82 => "Şiddetli sağanak",
            85 or 86 => "Kar sağanağı",
            95 => "Gök gürültülü fırtına",
            96 or 99 => "Dolulu fırtına",
            _ => "Bilinmiyor",
        };

        /// <summary>Tek renkli simge (Segoe UI Symbol): tema yazı rengini alır.</summary>
        public static string Icon(int code, bool day = true) => code switch
        {
            0 => day ? "☀" : "☾",
            1 or 2 => day ? "⛅" : "☁",
            3 => "☁",
            45 or 48 => "\U0001F32B",
            51 or 53 or 55 or 56 or 57 or 80 => "\U0001F326",
            61 or 63 or 65 or 66 or 67 or 81 or 82 => "\U0001F327",
            71 or 73 or 75 or 77 or 85 or 86 => "\U0001F328",
            95 or 96 or 99 => "⛈",
            _ => "☁",
        };

        public static string Deg(double t) => ((int)Math.Round(t)).ToString(Inv) + "°";

        /// <summary>En yüksek / en düşük: "↑11° ↓5°" (özet, panel ve 7 gün aynı biçim).</summary>
        public static string HiLo(double max, double min) => "↑" + Deg(max) + " ↓" + Deg(min);

        /// <summary>Gösterilecek yer adı: hiçbir yerde koordinat görünmez; ad yoksa ya da sayılardan oluşuyorsa "Konumum".</summary>
        public static string PlaceName(string s) =>
            string.IsNullOrWhiteSpace(s) || System.Text.RegularExpressions.Regex.IsMatch(s, @"^[\d\s.,;:°+\-NSEWKDBG]*$") ? "Konumum" : s.Trim();

        public static string DayName(DateTime d) => d.Date == DateTime.Today ? "Bugün" : Tr.DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek);

        // ---------------- Şehir arama (Open-Meteo geocoding) ----------------
        public class Place { public string Name, Label; public double Lat, Lon; }

        public static async Task<List<Place>> SearchAsync(string q)
        {
            var url = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=tr&format=json&name=" + Uri.EscapeDataString(q.Trim());
            var raw = await Http.GetStringAsync(url);
            var list = new List<Place>();
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("results", out var res)) return list;
            foreach (var p in res.EnumerateArray())
            {
                string S(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var name = S("name") ?? "";
                var parts = new[] { name, S("admin1"), S("country") }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct();
                list.Add(new Place
                {
                    Name = name,
                    Label = string.Join(", ", parts),
                    Lat = p.GetProperty("latitude").GetDouble(),
                    Lon = p.GetProperty("longitude").GetDouble(),
                });
            }
            return list;
        }

        // ---------------- Konum ----------------
        public enum LocResult { Ok, Denied, Failed }

        /// <summary>Windows konumu. İzin yoksa ya da konum kapalıysa Denied.</summary>
        public static async Task<(LocResult Result, double Lat, double Lon)> LocateAsync()
        {
            try
            {
                var acc = await Geolocator.RequestAccessAsync();
                if (acc != GeolocationAccessStatus.Allowed) return (LocResult.Denied, 0, 0);
                var g = new Geolocator { DesiredAccuracy = PositionAccuracy.Default };
                var pos = await g.GetGeopositionAsync(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(15));
                var p = pos.Coordinate.Point.Position;
                return (LocResult.Ok, p.Latitude, p.Longitude);
            }
            catch (UnauthorizedAccessException) { return (LocResult.Denied, 0, 0); }
            catch { return (LocResult.Failed, 0, 0); }
        }

        /// <summary>İki nokta arası km (haversine).</summary>
        public static double Km(double lat1, double lon1, double lat2, double lon2)
        {
            double R = 6371, dLat = (lat2 - lat1) * Math.PI / 180, dLon = (lon2 - lon1) * Math.PI / 180;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
        }

        // ---------------- Konumdan şehir adı (Nominatim) ----------------
        static DateTime _lastNominatim = DateTime.MinValue;
        static readonly SemaphoreSlim NomLock = new(1, 1);

        /// <summary>Koordinattan şehir/ilçe adı. Başarısızsa null. Saniyede en fazla 1 istek.</summary>
        public static async Task<string> ReverseAsync(double lat, double lon)
        {
            await NomLock.WaitAsync();
            try
            {
                var wait = _lastNominatim.AddSeconds(1.1) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait);
                _lastNominatim = DateTime.UtcNow;
                var url = "https://nominatim.openstreetmap.org/reverse?format=jsonv2&zoom=10&accept-language=tr&lat=" +
                          lat.ToString("0.####", Inv) + "&lon=" + lon.ToString("0.####", Inv);
                var raw = await Http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("address", out var a)) return null;
                foreach (var k in new[] { "city", "town", "village", "municipality", "county", "province", "state" })
                    if (a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()))
                        return v.GetString();
                return null;
            }
            catch { return null; }
            finally { NomLock.Release(); }
        }
    }
}
