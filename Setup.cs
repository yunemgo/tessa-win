using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Tessa
{
    /// <summary>
    /// Geliştirici test modu: TESSA_DEV_DIR ortam değişkeni bir klasör gösteriyorsa ayarlar oraya yazılır,
    /// portlar 100 kayar (53430/53431), tek örnek kilidi ayrıdır, firewall kuralları "Tessa DEV" grubuna girer,
    /// Başlat menüsü kısayoluna ve "Windows ile başlat" kaydına dokunulmaz. Normal kullanıcıda hiçbir etkisi yok.
    /// </summary>
    static class DevMode
    {
        public static readonly string Dir = Environment.GetEnvironmentVariable("TESSA_DEV_DIR");
        public static bool On => !string.IsNullOrWhiteSpace(Dir);
        /// <summary>Test kopyasını yatayda kaydırır (DIP), gerçek ada ile üst üste binmesin.</summary>
        /// <summary>Sadece test modunda (TESSA_DEV_SHOT=1): açılışta Ayarlar açılır ve ada kapanmaz (ekran görüntüsü için).</summary>
        public static bool Shot => On && Environment.GetEnvironmentVariable("TESSA_DEV_SHOT") == "1";
        /// <summary>Test modunda (TESSA_DEV_BRIDGE=1): ekran görüntüsü modunda da sunucu başlar, sadece 127.0.0.1 dinler (Firewall penceresi çıkmaz).</summary>
        public static bool LocalBridge => On && Environment.GetEnvironmentVariable("TESSA_DEV_BRIDGE") == "1";
        public static readonly int OffsetX = int.TryParse(Environment.GetEnvironmentVariable("TESSA_DEV_X"), out var x) ? x : 0;

        /// <summary>Sadece test modunda: dev klasörüne guard.log satırı yazar.</summary>
        public static void Log(string msg)
        {
            if (!On) return;
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(Dir, "guard.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + msg + Environment.NewLine); } catch { }
        }
    }

    /// <summary>
    /// İlk açılış sihirbazının Windows tarafı: Firewall kuralları ve ağ profili.
    /// Okuma yönetici yetkisi istemez (Firewall COM, WMI). Değiştirme, UAC ile yönetici olarak çalışan
    /// tek bir gizli PowerShell komutuyla yapılır; Tessa'nın kendisi yönetici olarak çalışmaz.
    /// Kurallar exe yoluna değil porta bağlıdır: güncellemeden ya da exe taşınmasından etkilenmez.
    /// </summary>
    static class NetSetup
    {
        public static string RuleGroup => DevMode.On ? "Tessa DEV" : "Tessa";
        const int ProfDomain = 1, ProfPrivate = 2;
        const int ProtoTcp = 6, ProtoUdp = 17, ProtoAny = 256;

        // ---------------- Firewall ----------------
        public class FwStatus
        {
            public bool Ok;           // Özel profilde iki port da açık (ya da Firewall kapalı)
            public bool FirewallOff;  // Özel profilde Windows Firewall kapalı
            public bool TcpOk, UdpOk;
            public bool AppBlocked;   // Windows'un "erişime izin ver" penceresinde iptal edilince yazdığı engelleme kuralı
            public string Error;      // okunamadıysa (ör. başka bir güvenlik duvarı yönetiyor)
        }

        public static FwStatus CheckFirewall()
        {
            var st = new FwStatus();
            try
            {
                var t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                object pol = Activator.CreateInstance(t);
                try
                {
                    bool on = (bool)t.InvokeMember("FirewallEnabled", BindingFlags.GetProperty, null, pol, new object[] { ProfPrivate });
                    if (!on) { st.Ok = st.FirewallOff = st.TcpOk = st.UdpOk = true; return st; }

                    string exe = Environment.ProcessPath ?? "";
                    bool tcpAllow = false, udpAllow = false, tcpBlock = false, udpBlock = false;
                    object rules = t.InvokeMember("Rules", BindingFlags.GetProperty, null, pol, null);
                    foreach (dynamic r in (IEnumerable)rules)
                    {
                        try
                        {
                            if (!(bool)r.Enabled || (int)r.Direction != 1) continue; // 1 = içeri
                            if (((int)r.Profiles & ProfPrivate) == 0) continue;
                            int proto = (int)r.Protocol;
                            // Store uygulamalarının ve servislerin kuralları exe yolu taşımaz ama sadece o pakete/servise uygulanır
                            string pkg = null, svc = null;
                            try { pkg = r.LocalAppPackageId as string; } catch { }
                            try { svc = r.ServiceName as string; } catch { }
                            if (!string.IsNullOrEmpty(pkg) || !string.IsNullOrEmpty(svc)) continue;
                            string app = r.ApplicationName as string;
                            bool forUs = string.IsNullOrEmpty(app) || SamePath(app, exe);
                            if (!forUs) continue;
                            string ports = r.LocalPorts as string;
                            // Exe yolu olmayan kural sadece portu açıkça yazıyorsa sayılır. "Tüm portlar, her program"
                            // görünen kurallar aslında Store uygulamalarına aittir (paket bilgisi COM'dan okunamıyor).
                            if (string.IsNullOrEmpty(app) && (string.IsNullOrWhiteSpace(ports) || ports.Trim() == "*")) continue;
                            bool tcp = (proto == ProtoTcp || proto == ProtoAny) && PortIn(ports, BridgeServer.HttpPort);
                            bool udp = (proto == ProtoUdp || proto == ProtoAny) && PortIn(ports, BridgeServer.UdpPort);
                            if ((int)r.Action == 1) { tcpAllow |= tcp; udpAllow |= udp; }
                            else if (!string.IsNullOrEmpty(app))
                            {
                                // Uygulamaya özel engelleme kuralı (Windows penceresinde iptal): her portu kapatır
                                st.AppBlocked = true;
                                tcpBlock |= tcp; udpBlock |= udp;
                            }
                        }
                        finally { Marshal.ReleaseComObject(r); }
                    }
                    st.TcpOk = tcpAllow && !tcpBlock;
                    st.UdpOk = udpAllow && !udpBlock;
                    st.Ok = st.TcpOk && st.UdpOk;
                }
                finally { Marshal.ReleaseComObject(pol); }
            }
            catch (Exception ex) { st.Error = ex.Message; }
            return st;
        }

        static bool SamePath(string a, string b)
        {
            try { a = Path.GetFullPath(Environment.ExpandEnvironmentVariables(a)); } catch { }
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>"*", "53330", "53000-54000", "80,443,53330" biçimlerini anlar.</summary>
        internal static bool PortIn(string spec, int port)
        {
            if (string.IsNullOrWhiteSpace(spec) || spec.Trim() == "*") return true;
            foreach (var part in spec.Split(','))
            {
                var p = part.Trim();
                int d = p.IndexOf('-');
                if (d > 0)
                {
                    if (int.TryParse(p[..d], out int a) && int.TryParse(p[(d + 1)..], out int b) && port >= a && port <= b) return true;
                }
                else if (int.TryParse(p, out int x) && x == port) return true;
            }
            return false;
        }

        static string Ps(string s) => "'" + s.Replace("'", "''") + "'";

        /// <summary>
        /// UAC ile: eski Tessa kurallarını siler, TCP/UDP izin kurallarını (Özel + Etki alanı) ve PC'nin Mobil etkin
        /// noktası için sadece paylaşım adresinde geçerli Ortak profil kurallarını ekler, Tessa exe'si için Windows'un yazdığı içeri engelleme kurallarını kaldırır.
        /// </summary>
        public static Task<(Elev Result, string Error)> FixFirewallAsync()
        {
            string g = RuleGroup, exe = Environment.ProcessPath ?? "";
            int tcp = BridgeServer.HttpPort, udp = BridgeServer.UdpPort;
            var sb = new StringBuilder();
            sb.AppendLine($"Get-NetFirewallRule -Group {Ps(g)} -ErrorAction SilentlyContinue | Remove-NetFirewallRule");
            sb.AppendLine($"New-NetFirewallRule -DisplayName {Ps(g + " (TCP " + tcp + ")")} -Group {Ps(g)} -Description {Ps("Tessa: cihaz bağlantısı")} " +
                          $"-Direction Inbound -Action Allow -Protocol TCP -LocalPort {tcp} -Profile Private,Domain | Out-Null");
            sb.AppendLine($"New-NetFirewallRule -DisplayName {Ps(g + " (UDP " + udp + ")")} -Group {Ps(g)} -Description {Ps("Tessa: cihaz bulma")} " +
                          $"-Direction Inbound -Action Allow -Protocol UDP -LocalPort {udp} -Profile Private,Domain | Out-Null");
            // PC'nin Mobil etkin noktası (Ortak sayılır): sadece paylaşım adresinde geçerli kurallar
            sb.Append(Hotspot.RuleScript(Hotspot.HostIp()));
            if (exe.Length > 0)
                sb.AppendLine($"Get-NetFirewallApplicationFilter -Program {Ps(exe)} -ErrorAction SilentlyContinue | Get-NetFirewallRule | " +
                              "Where-Object { $_.Direction -eq 'Inbound' -and $_.Action -eq 'Block' } | Remove-NetFirewallRule");
            return RunElevatedAsync(sb.ToString());
        }

        // ---------------- Ağ profili ----------------
        public class NetInfo { public string Name; public int Index; public int Category; } // 0 Ortak, 1 Özel, 2 Etki alanı

        /// <summary>Bağlı ve ağ geçidi olan (gerçek) ağların profilleri. Sanal adaptörler (WSL, Hyper-V) çoğunlukla geçitsizdir, atlanır.</summary>
        public static List<NetInfo> Networks()
        {
            var withGw = new HashSet<int>();
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var ip = n.GetIPProperties();
                    if (!ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
                    try { withGw.Add(ip.GetIPv4Properties().Index); } catch { }
                }
            }
            catch { }

            var all = new List<NetInfo>();
            using (var s = new ManagementObjectSearcher(@"root\StandardCimv2", "SELECT Name, InterfaceIndex, NetworkCategory FROM MSFT_NetConnectionProfile"))
            using (var res = s.Get())
            {
                foreach (ManagementObject m in res)
                    using (m)
                        all.Add(new NetInfo
                        {
                            Name = m["Name"] as string ?? "",
                            Index = Convert.ToInt32(m["InterfaceIndex"]),
                            Category = Convert.ToInt32(m["NetworkCategory"]),
                        });
            }
            var real = all.Where(n => withGw.Contains(n.Index)).ToList();
            return real.Count > 0 ? real : all;
        }

        public static Task<(Elev Result, string Error)> MakePrivateAsync(IEnumerable<int> ifIndexes)
        {
            var sb = new StringBuilder();
            foreach (var i in ifIndexes)
                sb.AppendLine($"Set-NetConnectionProfile -InterfaceIndex {i} -NetworkCategory Private");
            return RunElevatedAsync(sb.ToString());
        }

        // ---------------- UAC ----------------
        public enum Elev { Ok, Cancelled, Failed }

        /// <summary>
        /// Betiği UAC onayıyla yönetici olarak, penceresiz PowerShell'de çalıştırır. Kullanıcı "Hayır" derse
        /// Windows 1223 (ERROR_CANCELLED) döner: Cancelled. Hata metni geçici bir dosyadan okunur.
        /// </summary>
        public static async Task<(Elev Result, string Error)> RunElevatedAsync(string script)
        {
            var log = Path.Combine(Path.GetTempPath(), "tessa-setup-" + Guid.NewGuid().ToString("N") + ".txt");
            var full = "$ErrorActionPreference = 'Stop'\ntry {\n" + script +
                       "\n} catch {\n  Set-Content -LiteralPath " + Ps(log) + " -Value $_.Exception.Message -Encoding UTF8\n  exit 1\n}\nexit 0\n";
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " +
                Convert.ToBase64String(Encoding.Unicode.GetBytes(full)))
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            try
            {
                using var p = Process.Start(psi);
                if (p == null) return (Elev.Failed, "PowerShell başlatılamadı");
                var done = p.WaitForExitAsync();
                if (await Task.WhenAny(done, Task.Delay(TimeSpan.FromSeconds(90))) != done) return (Elev.Failed, "İşlem 90 saniyede bitmedi");
                if (p.ExitCode == 0) return (Elev.Ok, null);
                string msg = File.Exists(log) ? File.ReadAllText(log).Trim() : "";
                return (Elev.Failed, msg.Length > 0 ? msg : "Çıkış kodu " + p.ExitCode);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return (Elev.Cancelled, null); }
            catch (Exception ex) { return (Elev.Failed, ex.Message); }
            finally { try { File.Delete(log); } catch { } }
        }
    }
}
