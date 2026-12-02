using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace Tessa
{
    /// <summary>
    /// GitHub Releases'teki en yeni Tessa-Win.exe'yi indirip kendini değiştirir.
    /// - İndirme %AppData%\Tessa\update\ içine yapılır; toplam süre sınırı yoktur (yavaş bağlantıda da biter),
    ///   60 sn hiç veri gelmezse "durdu" hatası verir. Kesilirse sonraki denemede kaldığı yerden devam eder (HTTP Range).
    /// - Boyut GitHub'daki boyutla ve exe başlığıyla (MZ) doğrulanır.
    /// - Çalışan exe silinemez ama yeniden adlandırılabilir: eski exe ".old" olur, yeni exe yerine kopyalanır,
    ///   yeni Tessa "--updated-from PID" ile başlar ve eski süreç kapanana kadar bekler. ".old" sonraki açılışta silinir.
    /// - Her adım ve hata %AppData%\Tessa\update.log dosyasına yazılır.
    /// </summary>
    public static class Updater
    {
        const string Repo = "yunemgo/tessa-win";
        const int StallSeconds = 60;
        public const string UpdatedFromArg = "--updated-from";

        public class Info
        {
            public int Build;
            public string Url;
            public long Size;
        }

        public static string LogPath => Path.Combine(Settings.Dir, "update.log");
        static string UpdateDir => Path.Combine(Settings.Dir, "update");

        // Toplam süre sınırı yok: 74 MB'lık exe yavaş bağlantıda dakikalar sürebilir. Takılma, okuma başına ayrıca denetlenir.
        static readonly HttpClient Http = Make();

        static HttpClient Make()
        {
            var c = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Tessa-Win/" + Current);
            return c;
        }

        /// <summary>Çalışan sürümün numarası (1.0.N içindeki N; elle derlenen sürümde 0).</summary>
        public static int Current => System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.Build ?? 0;

        /// <summary>update.log'a zaman damgalı satır ekler (dosya 256 KB'ı geçerse baştan başlar).</summary>
        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [v{Current}] {msg}{Environment.NewLine}");
            }
            catch { }
        }

        public static async Task<Info> LatestAsync()
        {
            var url = $"https://api.github.com/repos/{Repo}/releases/latest";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            HttpResponseMessage r;
            try { r = await Http.SendAsync(req, cts.Token); }
            catch (Exception ex) { throw Fail("GitHub'a bağlanılamadı (internet/proxy?)", url, ex); }
            using (r)
            {
                var body = await r.Content.ReadAsStringAsync();
                if (!r.IsSuccessStatusCode)
                {
                    string why = $"GitHub yanıtı HTTP {(int)r.StatusCode}";
                    if ((r.StatusCode == HttpStatusCode.Forbidden || (int)r.StatusCode == 429) &&
                        r.Headers.TryGetValues("x-ratelimit-remaining", out var rem) && rem.FirstOrDefault() == "0")
                    {
                        var reset = r.Headers.TryGetValues("x-ratelimit-reset", out var rs) && long.TryParse(rs.FirstOrDefault(), out var sec)
                            ? DateTimeOffset.FromUnixTimeSeconds(sec).ToLocalTime().ToString("HH:mm") : "bir saat";
                        why = $"GitHub istek sınırı doldu (HTTP {(int)r.StatusCode}), {reset} sonrası tekrar dene";
                    }
                    Log($"Denetim HATA: {why} | {url} | {Trim(body)}");
                    throw new IOException(why);
                }
                using var doc = JsonDocument.Parse(body);
                var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
                var digits = new string(tag.Where(char.IsDigit).ToArray());
                if (!int.TryParse(digits, out var build)) { Log("Denetim: sürüm etiketi okunamadı: " + tag); return null; }
                foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        var i = new Info
                        {
                            Build = build,
                            Url = a.GetProperty("browser_download_url").GetString(),
                            Size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0,
                        };
                        Log($"Denetim: en yeni v{build} ({i.Size} bayt), çalışan v{Current}");
                        return i;
                    }
                }
                Log($"Denetim: v{build} sürümünde exe yok");
                return null;
            }
        }

        /// <summary>
        /// Yeni exe'yi indirir (kesilmişse kaldığı yerden devam eder) ve tam dosyanın yolunu döner.
        /// [progress]: (inen bayt, toplam bayt, bayt/sn).
        /// </summary>
        public static async Task<string> DownloadAsync(Info i, Action<long, long, double> progress)
        {
            Directory.CreateDirectory(UpdateDir);
            var final = Path.Combine(UpdateDir, $"Tessa-Win-v{i.Build}.exe");
            var part = final + ".part";
            // Başka sürümlerden kalan yarım/eski indirmeleri temizle
            foreach (var f in Directory.GetFiles(UpdateDir))
                if (!f.Equals(final, StringComparison.OrdinalIgnoreCase) && !f.Equals(part, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(f); } catch { }

            if (File.Exists(final) && Valid(final, i.Size)) { Log("İndirme: zaten tam inmiş " + final); return final; }

            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (i.Size > 0 && have > i.Size) { File.Delete(part); have = 0; }
            Log($"İndirme başlıyor: {i.Url} -> {part} (mevcut {have} / {i.Size} bayt)");

            using var req = new HttpRequestMessage(HttpMethod.Get, i.Url);
            if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
            HttpResponseMessage r;
            using (var head = new CancellationTokenSource(TimeSpan.FromSeconds(StallSeconds)))
            {
                try { r = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, head.Token); }
                catch (Exception ex) { throw Fail("İndirme sunucusuna bağlanılamadı", i.Url, ex); }
            }
            using (r)
            {
                if (r.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) { File.Delete(part); have = 0; throw Fail("Yarım indirme geçersizdi, silindi; tekrar dene", i.Url, null, 416); }
                if (!r.IsSuccessStatusCode) throw Fail($"İndirme HTTP {(int)r.StatusCode}", i.Url, null, (int)r.StatusCode);
                bool append = have > 0 && r.StatusCode == HttpStatusCode.PartialContent;
                if (!append) have = 0; // sunucu devam etmeyi desteklemediyse baştan
                long total = i.Size > 0 ? i.Size : have + (r.Content.Headers.ContentLength ?? 0);
                Log($"İndirme yanıtı HTTP {(int)r.StatusCode}, {(append ? "devam ediyor" : "baştan")}, toplam {total} bayt");

                using var src = await r.Content.ReadAsStreamAsync();
                using var fs = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
                var buf = new byte[1 << 16];
                var sw = Stopwatch.StartNew();
                long startHave = have;
                long lastReport = 0;
                while (true)
                {
                    int n;
                    using (var stall = new CancellationTokenSource(TimeSpan.FromSeconds(StallSeconds)))
                    {
                        try { n = await src.ReadAsync(buf, 0, buf.Length, stall.Token); }
                        catch (OperationCanceledException) { throw Fail($"İndirme durdu: {StallSeconds} sn veri gelmedi ({have / 1048576} / {total / 1048576} MB indi, sonraki denemede devam eder)", i.Url, null); }
                        catch (Exception ex) { throw Fail($"İndirme kesildi ({have / 1048576} / {total / 1048576} MB indi, sonraki denemede devam eder)", i.Url, ex); }
                    }
                    if (n <= 0) break;
                    await fs.WriteAsync(buf, 0, n);
                    have += n;
                    if (sw.ElapsedMilliseconds - lastReport > 500)
                    {
                        lastReport = sw.ElapsedMilliseconds;
                        var secs = sw.Elapsed.TotalSeconds;
                        progress?.Invoke(have, total, secs > 0.5 ? (have - startHave) / secs : 0);
                    }
                }
                progress?.Invoke(have, total, 0);
            }

            if (i.Size > 0 && have != i.Size)
                throw Fail($"Eksik indi: {have} / {i.Size} bayt (sonraki denemede devam eder)", i.Url, null);
            if (!Valid(part, i.Size))
            {
                try { File.Delete(part); } catch { }
                throw Fail("İndirilen dosya geçerli bir exe değil, silindi", i.Url, null);
            }
            File.Move(part, final, true);
            Log($"İndirme tamam: {final} ({have} bayt)");
            return final;
        }

        static bool Valid(string path, long size)
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.Length < 1_000_000 || (size > 0 && fi.Length != size)) return false;
                using var f = File.OpenRead(path);
                return f.ReadByte() == 'M' && f.ReadByte() == 'Z';
            }
            catch { return false; }
        }

        /// <summary>
        /// İnen exe'yi çalışan exe'nin yerine koyar ve Tessa'yı yeniden başlatır.
        /// Çalışan exe yeniden adlandırılabildiği için betik ya da bekleme gerekmez. Hata olursa eski exe geri konur.
        /// </summary>
        public static void ApplyAndRestart(string newExe)
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                throw Fail("Çalışan exe'nin yolu bulunamadı", exe ?? "(boş)", null);
            var dir = Path.GetDirectoryName(exe);
            var old = exe + ".old";
            Log($"Değiştirme: {exe} <- {newExe}");

            try { if (File.Exists(old)) File.Delete(old); } catch { }
            try { File.Move(exe, old); }
            catch (Exception ex) { throw Fail($"Exe'nin klasörüne yazılamıyor: {dir}", exe, ex); }
            try { File.Copy(newExe, exe, false); }
            catch (Exception ex)
            {
                try { File.Move(old, exe); } catch (Exception back) { Log("GERİ ALMA HATA: " + back.Message); }
                throw Fail("Yeni exe yerine konamadı, eski sürüm geri alındı", exe, ex);
            }
            try { File.Delete(newExe); } catch { }

            Log($"Yeniden başlatılıyor: {exe} {UpdatedFromArg} {Environment.ProcessId}");
            try
            {
                Process.Start(new ProcessStartInfo(exe, $"{UpdatedFromArg} {Environment.ProcessId}") { UseShellExecute = false, WorkingDirectory = dir });
            }
            catch (Exception ex)
            {
                // Yeni exe başlatılamadı: eskisini geri koy ki Tessa bozulmasın
                try { File.Delete(exe); File.Move(old, exe); } catch (Exception back) { Log("GERİ ALMA HATA: " + back.Message); }
                throw Fail("Yeni sürüm başlatılamadı, eski sürüm geri alındı", exe, ex);
            }
            Application.Current.Shutdown();
        }

        /// <summary>
        /// Açılışta çağrılır: güncellemeden sonra başlatıldıysak eski sürecin kapanmasını bekler (tek örnek kilidi ve
        /// port 53330 serbest kalsın), sonra kalan ".old" dosyasını siler.
        /// </summary>
        public static void OnStartup(string[] args)
        {
            int idx = Array.IndexOf(args, UpdatedFromArg);
            if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out var pid))
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (!p.WaitForExit(20000)) Log($"Uyarı: eski süreç {pid} 20 sn içinde kapanmadı");
                }
                catch { /* zaten kapanmış */ }
                Log($"Güncelleme sonrası açıldı: v{Current} ({Environment.ProcessPath})");
            }
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            // Eski güncelleyiciden (v11 ve öncesi) kalan yarım indirme
            try { if (File.Exists(exe + ".new")) { File.Delete(exe + ".new"); Log("Eski yarım indirme silindi: " + exe + ".new"); } } catch { }
            var old = exe + ".old";
            if (!File.Exists(old)) return;
            _ = Task.Run(async () =>
            {
                for (int k = 0; k < 10; k++)
                {
                    try { File.Delete(old); Log("Eski sürüm silindi: " + old); return; }
                    catch { await Task.Delay(2000); }
                }
                Log("Eski sürüm silinemedi: " + old);
            });
        }

        static IOException Fail(string msg, string where, Exception ex, int http = 0)
        {
            var detail = ex == null ? "" : $" | {ex.GetType().Name}: {Inner(ex)}";
            if (ex is HttpRequestException hre && hre.StatusCode != null) http = (int)hre.StatusCode;
            Log($"HATA: {msg}{(http > 0 ? $" (HTTP {http})" : "")} | {where}{detail}");
            return new IOException(ex == null ? msg : $"{msg}: {Inner(ex)}", ex);
        }

        static string Inner(Exception ex)
        {
            while (ex.InnerException != null) ex = ex.InnerException;
            return ex.Message;
        }

        static string Trim(string s) => s == null ? "" : (s.Length > 300 ? s.Substring(0, 300) + "..." : s).Replace('\n', ' ');
    }
}
