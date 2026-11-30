using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace Tessa
{
    /// <summary>GitHub Releases'teki en yeni Tessa-Win.exe'yi indirip kendini değiştirir.</summary>
    public static class Updater
    {
        const string Repo = "yunemgo/tessa-win";

        public class Info
        {
            public int Build;
            public string Url;
        }

        static readonly HttpClient Http = Make();

        static HttpClient Make()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Tessa-Win");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return c;
        }

        /// <summary>Çalışan sürümün numarası (1.0.N içindeki N; elle derlenen sürümde 0).</summary>
        public static int Current => System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.Build ?? 0;

        public static async Task<Info> LatestAsync()
        {
            var json = await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            var digits = new string(tag.Where(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out var build)) return null;
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return new Info { Build = build, Url = a.GetProperty("browser_download_url").GetString() };
            }
            return null;
        }

        public static async Task DownloadAndRestart(Info i)
        {
            var exe = Environment.ProcessPath;
            var tmp = exe + ".new";
            using (var r = await Http.GetAsync(i.Url, HttpCompletionOption.ResponseHeadersRead))
            {
                r.EnsureSuccessStatusCode();
                using var fs = File.Create(tmp);
                await r.Content.CopyToAsync(fs);
            }
            if (new FileInfo(tmp).Length < 100_000) throw new IOException("İndirilen dosya bozuk");

            // Çalışan exe kendini değiştiremez: kapandıktan sonra cmd değiştirip yeniden başlatır
            var args = $"/c \"ping 127.0.0.1 -n 3 >nul & move /y \"{tmp}\" \"{exe}\" & start \"\" \"{exe}\"\"";
            Process.Start(new ProcessStartInfo("cmd.exe", args) { CreateNoWindow = true, UseShellExecute = false });
            Application.Current.Shutdown();
        }
    }
}
