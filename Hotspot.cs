using System.Collections;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace Tessa
{
    /// <summary>
    /// Windows Mobil etkin nokta (paylaşım): aç/kapat, durum, ağ adı/şifre ve Tessa'nın bu ağda çalışması için firewall kuralı.
    /// Aç/kapat yönetici izni istemez. Firewall: paylaşım adaptörünün ağ profili yoktur, Windows onu Ortak sayar;
    /// bu yüzden ek kural Ortak profilde ama sadece PC'nin paylaşım adresinde (varsayılan 192.168.137.1) ve o alt ağdan
    /// gelen bağlantılar için geçerlidir. Kafe Wi-Fi'ı gibi başka Ortak ağlarda PC bu adresi alamaz, port kapalı kalır.
    /// </summary>
    static class Hotspot
    {
        public class State
        {
            public bool On, Busy;
            public int Clients;
            public string Error; // durum okunamadıysa
        }

        static ConnectionProfile InternetProfile() => NetworkInformation.GetInternetConnectionProfile();

        /// <summary>Paylaşımı yönetebilecek bir manager: önce internet bağlantısı, yoksa paylaşımı açık herhangi bir profil.</summary>
        static NetworkOperatorTetheringManager Manager(bool needOn = false)
        {
            var p = InternetProfile();
            if (p != null)
            {
                try
                {
                    if (NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(p) == TetheringCapability.Enabled)
                    {
                        var m = NetworkOperatorTetheringManager.CreateFromConnectionProfile(p);
                        if (!needOn || m.TetheringOperationalState == TetheringOperationalState.On) return m;
                    }
                }
                catch { }
            }
            foreach (var cp in NetworkInformation.GetConnectionProfiles())
            {
                try
                {
                    if (NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(cp) != TetheringCapability.Enabled) continue;
                    var m = NetworkOperatorTetheringManager.CreateFromConnectionProfile(cp);
                    if (m.TetheringOperationalState == TetheringOperationalState.On) return m;
                }
                catch { }
            }
            return null;
        }

        public static State Read()
        {
            var st = new State();
            try
            {
                var m = Manager(needOn: true) ?? Manager();
                if (m == null) return st;
                var s = m.TetheringOperationalState;
                st.On = s == TetheringOperationalState.On;
                st.Busy = s == TetheringOperationalState.InTransition;
                if (st.On) st.Clients = (int)m.ClientCount;
            }
            catch (Exception ex) { st.Error = ex.Message; }
            return st;
        }

        /// <summary>Açar ya da kapatır. Başarılıysa null, değilse kullanıcıya gösterilecek Türkçe hata.</summary>
        public static async Task<string> SetAsync(bool on)
        {
            try
            {
                if (!on)
                {
                    var m = Manager(needOn: true);
                    if (m == null) return null; // zaten kapalı
                    var r = await m.StopTetheringAsync();
                    return r.Status == TetheringOperationStatus.Success ? null : Explain(r.Status, r.AdditionalErrorMessage, false);
                }

                var p = InternetProfile();
                if (p == null || p.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.None)
                    return "Paylaşılacak internet bağlantısı yok. Önce PC'yi internete bağlayın.";
                var cap = NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(p);
                if (cap != TetheringCapability.Enabled) return Explain(cap);
                var mgr = NetworkOperatorTetheringManager.CreateFromConnectionProfile(p);
                if (mgr.TetheringOperationalState == TetheringOperationalState.On) return null;
                var res = await mgr.StartTetheringAsync();
                if (res.Status == TetheringOperationStatus.Success || res.Status == (TetheringOperationStatus)9 /* AlreadyOn (yeni SDK) */) return null;
                return Explain(res.Status, res.AdditionalErrorMessage, true);
            }
            catch (UnauthorizedAccessException) { return "Windows izin vermedi (paylaşım yönetici tarafından kısıtlanmış olabilir)."; }
            catch (Exception ex) { return (on ? "Paylaşım açılamadı: " : "Paylaşım kapatılamadı: ") + ex.Message; }
        }

        static string Explain(TetheringCapability c) => c switch
        {
            TetheringCapability.DisabledByGroupPolicy => "Paylaşım yönetici (grup ilkesi) tarafından kapatılmış.",
            TetheringCapability.DisabledByHardwareLimitation => "Wi-Fi kartınız paylaşımı desteklemiyor.",
            TetheringCapability.DisabledByOperator => "Bu internet bağlantısı paylaşılamıyor (operatör izin vermiyor).",
            TetheringCapability.DisabledBySku => "Bu Windows sürümü paylaşımı desteklemiyor.",
            TetheringCapability.DisabledBySystemCapability => "Windows bu uygulamanın paylaşımı açmasına izin vermiyor.",
            TetheringCapability.DisabledByRequiredAppNotInstalled => "Paylaşım için gereken operatör uygulaması kurulu değil.",
            _ => "Bu bağlantı paylaşılamıyor (Wi-Fi kartı desteklemiyor ya da Windows izin vermiyor).",
        };

        static string Explain(TetheringOperationStatus s, string extra, bool starting) => s switch
        {
            TetheringOperationStatus.WiFiDeviceOff => "Wi-Fi kapalı. Önce Wi-Fi'ı açın.",
            TetheringOperationStatus.BluetoothDeviceOff => "Bluetooth kapalı (paylaşım Bluetooth üzerinden ayarlı).",
            TetheringOperationStatus.MobileBroadbandDeviceOff => "Mobil veri kapalı.",
            TetheringOperationStatus.NetworkLimitedConnectivity => "İnternet bağlantısı sınırlı, paylaşılamıyor.",
            TetheringOperationStatus.OperationInProgress => "Paylaşım şu an değiştiriliyor, birazdan tekrar deneyin.",
            TetheringOperationStatus.EntitlementCheckFailure or TetheringOperationStatus.EntitlementCheckTimeout
                => "Operatör bu bağlantının paylaşılmasına izin vermedi.",
            (TetheringOperationStatus)10 /* RadioRestriction */ => "Wi-Fi kartı şu an paylaşım yapamıyor (uçak modu ya da kısıtlama).",
            (TetheringOperationStatus)11 /* BandInterference */ => "Wi-Fi kartı bu bantta paylaşım yapamıyor. Mobil etkin nokta ayarlarından bandı değiştirin.",
            _ => (starting ? "Paylaşım açılamadı" : "Paylaşım kapatılamadı") + (string.IsNullOrWhiteSpace(extra) ? "." : ": " + extra.Trim()),
        };

        /// <summary>Ağ adı ve şifre (paylaşım kapalıyken de okunur). Okunamazsa null.</summary>
        public static (string Ssid, string Pass)? Config()
        {
            try
            {
                var m = Manager(needOn: true) ?? Manager();
                if (m == null) return null;
                var c = m.GetCurrentAccessPointConfiguration();
                return (c.Ssid, c.Passphrase);
            }
            catch { return null; }
        }

        // ---------------- Firewall ----------------

        /// <summary>
        /// PC'nin paylaşım ağındaki adresi: açık adaptörde 192.168.137.x/24 ya da Wi-Fi Direct adaptörünün adresi;
        /// yoksa Windows'un ICS ayarı (ScopeAddress), o da yoksa 192.168.137.1.
        /// </summary>
        public static string HostIp()
        {
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up) continue;
                    if (n.Description.IndexOf("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    foreach (var a in n.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
                            return a.Address.ToString();
                }
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters");
                if (k?.GetValue("ScopeAddress") is string s && IPAddress.TryParse(s, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork)
                    return s;
            }
            catch { }
            return "192.168.137.1";
        }

        static string Subnet24(string ip)
        {
            var b = IPAddress.Parse(ip).GetAddressBytes();
            return $"{b[0]}.{b[1]}.{b[2]}.0/24";
        }

        const int ProfPublic = 4, ProtoTcp = 6, ProtoUdp = 17, ProtoAny = 256;

        /// <summary>Ortak profilde paylaşım adresine gelen TCP ve UDP bağlantılarına izin var mı (yöneticisiz okunur).</summary>
        public static bool FirewallOk(string ip)
        {
            try
            {
                var t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                object pol = Activator.CreateInstance(t);
                try
                {
                    bool on = (bool)t.InvokeMember("FirewallEnabled", BindingFlags.GetProperty, null, pol, new object[] { ProfPublic });
                    if (!on) return true;
                    string exe = Environment.ProcessPath ?? "";
                    bool tcp = false, udp = false;
                    object rules = t.InvokeMember("Rules", BindingFlags.GetProperty, null, pol, null);
                    foreach (dynamic r in (IEnumerable)rules)
                    {
                        try
                        {
                            if (!(bool)r.Enabled || (int)r.Direction != 1 || (int)r.Action != 1) continue;
                            if (((int)r.Profiles & ProfPublic) == 0) continue;
                            string pkg = null, svc = null;
                            try { pkg = r.LocalAppPackageId as string; } catch { }
                            try { svc = r.ServiceName as string; } catch { }
                            if (!string.IsNullOrEmpty(pkg) || !string.IsNullOrEmpty(svc)) continue;
                            string app = r.ApplicationName as string;
                            if (!string.IsNullOrEmpty(app) && !string.Equals(app, exe, StringComparison.OrdinalIgnoreCase)) continue;
                            string ports = r.LocalPorts as string;
                            if (string.IsNullOrEmpty(app) && (string.IsNullOrWhiteSpace(ports) || ports.Trim() == "*")) continue;
                            // Sadece adrese bağlı kurallar sayılır. Her adreste geçerli Ortak kural (ör. Windows'un "erişime izin ver"
                            // penceresinden kalan exe kuralı) bütün Ortak ağlarda portu açar: onu sayarsak düzeltme hiç önerilmez.
                            string la = r.LocalAddresses as string;
                            if (string.IsNullOrWhiteSpace(la) || la.Trim() == "*" || !AddrIn(la, ip)) continue;
                            int proto = (int)r.Protocol;
                            tcp |= (proto == ProtoTcp || proto == ProtoAny) && NetSetup.PortIn(ports, BridgeServer.HttpPort);
                            udp |= (proto == ProtoUdp || proto == ProtoAny) && NetSetup.PortIn(ports, BridgeServer.UdpPort);
                        }
                        finally { Marshal.ReleaseComObject(r); }
                    }
                    return tcp && udp;
                }
                finally { Marshal.ReleaseComObject(pol); }
            }
            catch { return false; }
        }

        /// <summary>Firewall adres listesi ("*", "192.168.137.1/255.255.255.255,10.0.0.0/255.0.0.0", aralık) ip'yi kapsıyor mu.</summary>
        static bool AddrIn(string spec, string ip)
        {
            if (string.IsNullOrWhiteSpace(spec) || spec.Trim() == "*") return true;
            uint x = ToUint(IPAddress.Parse(ip));
            foreach (var part in spec.Split(','))
            {
                var p = part.Trim();
                try
                {
                    int slash = p.IndexOf('/'), dash = p.IndexOf('-');
                    if (slash > 0)
                    {
                        uint a = ToUint(IPAddress.Parse(p[..slash]));
                        var m = p[(slash + 1)..];
                        uint mask = m.Contains('.') ? ToUint(IPAddress.Parse(m)) : (int.Parse(m) == 0 ? 0 : uint.MaxValue << (32 - int.Parse(m)));
                        if ((x & mask) == (a & mask)) return true;
                    }
                    else if (dash > 0)
                    {
                        uint a = ToUint(IPAddress.Parse(p[..dash])), b = ToUint(IPAddress.Parse(p[(dash + 1)..]));
                        if (x >= a && x <= b) return true;
                    }
                    else if (IPAddress.TryParse(p, out var one) && one.AddressFamily == AddressFamily.InterNetwork && ToUint(one) == x) return true;
                }
                catch { }
            }
            return false;
        }

        static uint ToUint(IPAddress a)
        {
            var b = a.GetAddressBytes();
            return b.Length != 4 ? 0 : (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
        }

        static string Ps(string s) => "'" + s.Replace("'", "''") + "'";

        /// <summary>Paylaşım kurallarını yazan PowerShell satırları (eskileri silinir). FixFirewallAsync de bunu kullanır.</summary>
        public static string RuleScript(string ip)
        {
            string g = NetSetup.RuleGroup, sub = Subnet24(ip);
            int tcp = BridgeServer.HttpPort, udp = BridgeServer.UdpPort;
            string pre = g + " Paylaşım";
            var sb = new StringBuilder();
            sb.AppendLine($"Get-NetFirewallRule -Group {Ps(g)} -ErrorAction SilentlyContinue | Where-Object {{ $_.DisplayName -like {Ps(pre + "*")} }} | Remove-NetFirewallRule");
            sb.AppendLine($"New-NetFirewallRule -DisplayName {Ps(pre + " (TCP " + tcp + ")")} -Group {Ps(g)} -Description {Ps("Tessa: PC'nin Mobil etkin noktasına bağlı cihazlar (sadece bu ağ)")} " +
                          $"-Direction Inbound -Action Allow -Protocol TCP -LocalPort {tcp} -Profile Public -LocalAddress {ip} -RemoteAddress {sub} | Out-Null");
            sb.AppendLine($"New-NetFirewallRule -DisplayName {Ps(pre + " (UDP " + udp + ")")} -Group {Ps(g)} -Description {Ps("Tessa: PC'nin Mobil etkin noktasında cihaz bulma (sadece bu ağ)")} " +
                          $"-Direction Inbound -Action Allow -Protocol UDP -LocalPort {udp} -Profile Public -LocalAddress {ip},255.255.255.255,{BroadcastOf(ip)} -RemoteAddress {sub} | Out-Null");
            // Windows'un "erişime izin ver" penceresi Tessa exe'si için Ortak profilde de izin yazmış olabilir: o kural her
            // Ortak ağda (kafe Wi-Fi'ı) bütün portları açar. Ortak'ı çıkar (Özel/Etki alanı kalır; sadece Ortak ise sil).
            string exe = Environment.ProcessPath ?? "";
            if (exe.Length > 0)
                sb.AppendLine($"Get-NetFirewallApplicationFilter -Program {Ps(exe)} -ErrorAction SilentlyContinue | Get-NetFirewallRule | " +
                              "Where-Object { $_.Direction -eq 'Inbound' -and $_.Action -eq 'Allow' } | ForEach-Object { " +
                              "$p = [int]$_.Profile; if ($p -eq 0) { $p = 7 }; if ($p -band 4) { $n = $p -band 3; " +
                              "if ($n -eq 0) { $_ | Remove-NetFirewallRule } else { $_ | Set-NetFirewallRule -Profile $n } } }");
            return sb.ToString();
        }

        static string BroadcastOf(string ip)
        {
            var b = IPAddress.Parse(ip).GetAddressBytes();
            return $"{b[0]}.{b[1]}.{b[2]}.255";
        }

        public static Task<(NetSetup.Elev Result, string Error)> FixFirewallAsync(string ip) => NetSetup.RunElevatedAsync(RuleScript(ip));
    }
}
