using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Tessa
{
    /// <summary>Cihaza gönderilmeyi bekleyen dosya.</summary>
    public class Offer
    {
        public string Id;
        public string Name;
        public string Mime;
        public long Size;
        public string Path;
        /// <summary>Metin gönderimi: poll yanıtında "text" olarak da gider (yeni cihaz bildirim gösterir, eski cihaz .txt dosyasını kaydeder).</summary>
        public string Text;
        public SharedDir S;
        /// <summary>Cihazın dönüştürme isteğinin (/convert) sonucu: iş kimliği, işteki sonuç sayısı, hata (dosyasız öğe).</summary>
        public string Conv, Err;
        public int ConvN;
        public long Created = DateTime.UtcNow.Ticks;
    }

    /// <summary>100 MB ve üstü aktarımların ilerleme bilgisi (kartta çubuk olarak gösterilir).</summary>
    public class Xfer
    {
        public string Id = "", Name = "", Msg = "";
        public long Total, Done, Started;
        public bool Up;          // true: cihazdan PC'ye
        public int State = 1;    // 1 sürüyor, 2 bitti, 3 kesildi/iptal
    }

    /// <summary>Aynı dosyayı alacak birden çok cihaz için ortak klasör; son cihaz alınca silinir.</summary>
    public class SharedDir
    {
        public string Dir;
        public int Refs;
    }

    /// <summary>
    /// Cihazlarla doğrudan konuşan küçük sunucu (ek paket yok). Bağlantılar TLS ile şifrelidir (kendinden imzalı sertifika, telefon parmak izini sabitler).
    ///  - UDP 53331: cihaz "TESSA?" diye bağırır, PC yanıt verir (otomatik bulma)
    ///  - TCP 53330: HTTP. /pair, /poll (uzun bekleme), /file/{id}, /ack/{id}, /upload
    /// Cihaz PC'ye bağlanır ve bağlantıyı açık tutar; PC bir dosya gönderince poll hemen döner.
    /// </summary>
    public class BridgeServer
    {
        // Geliştirici test modunda (DevMode.On) 100 kayar: açık olan gerçek Tessa ile çakışmasın
        public static readonly int HttpPort = DevMode.On ? 53430 : 53330, UdpPort = DevMode.On ? 53431 : 53331;
        public const long BigBytes = 100L * 1024 * 1024;

        readonly Settings _s;
        TcpListener _tcp;
        UdpClient _udp;
        class Dev
        {
            public string Token, Name;
            public List<Offer> Queue = new List<Offer>();
            public List<TaskCompletionSource<bool>> Waiters = new List<TaskCompletionSource<bool>>();
            public long LastPoll;
            public Xfer X;
            public int PdfBusy;   // bu cihazdan gelen, PDF'e çevrilmekte olan dosya sayısı
        }
        readonly Dictionary<string, Dev> _devs = new Dictionary<string, Dev>();
        readonly object _lock = new object();
        int _fails;

        X509Certificate2 _cert;

        /// <summary>Sertifikanın SHA-256 parmak izi (büyük harf hex). Cihaz bunu sabitler (pinning).</summary>
        public string Fingerprint { get; private set; } = "";

        /// <summary>Ekranda göstermek için kısa biçim: "AB12 CD34 EF56 7890".</summary>
        public string FingerprintShort =>
            Fingerprint.Length >= 16 ? string.Join(" ", Enumerable.Range(0, 4).Select(i => Fingerprint.Substring(i * 4, 4))) : "";

        public string PairCode { get; private set; } = "";
        bool _inboxWarned;
        /// <summary>Gelen dosya klasörü. Ayarlardaki klasör oluşturulamıyorsa (sürücü yok, izin yok...)
        /// Belgeler\Tessa kullanılır ve InboxFallback bir kez tetiklenir. Ayar değiştirilmez: sürücü geri gelince eski yer kullanılır.</summary>
        public string InboxDir
        {
            get
            {
                var p = _s.InboxPath;
                if (!string.IsNullOrWhiteSpace(p))
                {
                    try { Directory.CreateDirectory(p); _inboxWarned = false; return p; }
                    catch { }
                    if (!_inboxWarned) { _inboxWarned = true; InboxFallback?.Invoke(p); }
                }
                return Settings.DefaultInbox;
            }
        }
        public event Action<string> InboxFallback;  // (erişilemeyen klasör) herhangi bir thread'den
        public string OutboxDir => System.IO.Path.Combine(Settings.Dir, "outbox");

        public const int MaxDevices = 4;
        public event Action<string, string> Received;   // (dosya yolu, cihaz token'ı) cihazdan dosya geldi (herhangi bir thread)
        public event Action Paired;             // eşleşme tamamlandı (herhangi bir thread)
        public event Action<string> PairRejected; // (cihaz modeli) en fazla 4 cihaz: yeni cihaz reddedildi
        public event Action<string, string> PdfFailed; // (dosya adı, hata) gelen Office dosyası PDF'e çevrilemedi, orijinal kaydedildi
        public event Action<string, string> TextReceived; // (metin, cihaz token'ı) cihazdan metin geldi (herhangi bir thread)
        public const int MaxText = 1024 * 1024;

        public BridgeServer(Settings s)
        {
            _s = s;
            foreach (var d in _s.Devices) _devs[d.Token] = new Dev { Token = d.Token, Name = d.Name };
        }

        public bool IsPaired { get { lock (_lock) return _devs.Count > 0; } }
        static bool Fresh(Dev d) => (DateTime.UtcNow.Ticks - Interlocked.Read(ref d.LastPoll)) < TimeSpan.FromSeconds(45).Ticks;
        public bool Online { get { lock (_lock) return _devs.Values.Any(Fresh); } }
        /// <summary>Şu an bağlı cihazların adları (virgülle).</summary>
        public string OnlineNames { get { lock (_lock) return string.Join(", ", _devs.Values.Where(Fresh).Select(d => d.Name)); } }
        public string AllNames { get { lock (_lock) return string.Join(", ", _devs.Values.Select(d => d.Name)); } }
        public int Pending { get { lock (_lock) return _devs.Values.Sum(d => d.Queue.Count); } }

        public class DeviceInfo
        {
            public string Token, Name, Model;
            public bool Online, AutoSend;
            public int Pending;
            public int PdfBusy;
            // Büyük dosya aktarımı (XState 0 = yok)
            public int XState;
            public string XName = "", XMsg = "";
            public long XTotal, XDone, XStarted;
            public bool XUp;
        }

        /// <summary>Eşleşmiş cihazların anlık durumu (eşleşme sırasıyla).</summary>
        public List<DeviceInfo> Snapshot()
        {
            lock (_lock)
            {
                var list = new List<DeviceInfo>();
                foreach (var pd in _s.Devices)
                {
                    _devs.TryGetValue(pd.Token, out var d);
                    list.Add(new DeviceInfo
                    {
                        Token = pd.Token,
                        Name = pd.Name,
                        Model = pd.Model ?? "",
                        AutoSend = pd.AutoSend,
                        Online = d != null && Fresh(d),
                        Pending = d?.Queue.Count ?? 0,
                        PdfBusy = d?.PdfBusy ?? 0,
                        XState = d?.X?.State ?? 0,
                        XName = d?.X?.Name ?? "",
                        XMsg = d?.X?.Msg ?? "",
                        XTotal = d?.X?.Total ?? 0,
                        XDone = d?.X?.Done ?? 0,
                        XStarted = d?.X?.Started ?? 0,
                        XUp = d?.X?.Up ?? false,
                    });
                }
                return list;
            }
        }

        public void SetAuto(string token, bool on)
        {
            lock (_lock)
            {
                var pd = _s.Devices.FirstOrDefault(x => x.Token == token);
                if (pd != null) pd.AutoSend = on;
            }
            _s.Save();
        }

        /// <summary>Biten/kesilen aktarım bilgisini karttan kaldırır (çarpı düğmesi).</summary>
        public void ClearXfer(string token)
        {
            lock (_lock)
            {
                if (_devs.TryGetValue(token, out var d) && d.X != null && d.X.State != 1) d.X = null;
            }
        }

        public void Rename(string token, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            lock (_lock)
            {
                var pd = _s.Devices.FirstOrDefault(x => x.Token == token);
                if (pd != null) pd.Name = name;
                if (_devs.TryGetValue(token, out var d)) d.Name = name;
            }
            _s.Save();
        }

        /// <summary>"Cihaz 1", "Cihaz 2"...: kullanılmayan en küçük numara (_lock içinde çağrılır).</summary>
        string NextDefaultName()
        {
            for (int i = 1; ; i++)
            {
                var n = "Cihaz " + i;
                if (!_s.Devices.Any(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase))) return n;
            }
        }

        /// <summary>Tek bir cihazın eşleşmesini siler (kuyruğundaki dosyalar da gider).</summary>
        public void Remove(string token)
        {
            lock (_lock)
            {
                _s.Devices.RemoveAll(x => x.Token == token);
                if (_devs.TryGetValue(token, out var d))
                {
                    foreach (var o in d.Queue)
                        if (o.S != null && Interlocked.Decrement(ref o.S.Refs) <= 0) { try { Directory.Delete(o.S.Dir, true); } catch { } }
                    d.Queue.Clear();
                    foreach (var w in d.Waiters) w.TrySetResult(true);
                    _devs.Remove(token);
                }
            }
            _s.Save();
        }

        void NewCode() { PairCode = Random.Shared.Next(100000, 1000000).ToString(); _fails = 0; }

        public void Unpair()
        {
            lock (_lock) { _devs.Clear(); _s.Devices.Clear(); }
            _s.Save();
            NewCode();
        }

        /// <summary>Kendinden imzalı sertifikayı yükler, yoksa üretir. Anahtar PC'den hiç çıkmaz.</summary>
        static X509Certificate2 LoadOrCreateCert()
        {
            var path = System.IO.Path.Combine(Settings.Dir, "tls.pfx");
            try
            {
                if (File.Exists(path))
                {
                    var old = new X509Certificate2(path, "", X509KeyStorageFlags.Exportable);
                    if (old.HasPrivateKey && old.NotAfter > DateTime.Now.AddDays(60)) return old;
                }
            }
            catch { }
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=Tessa-" + Environment.MachineName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
            var tmp = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
            var pfx = tmp.Export(X509ContentType.Pfx, "");
            try { Directory.CreateDirectory(Settings.Dir); File.WriteAllBytes(path, pfx); } catch { }
            // Windows'ta SslStream için anahtarın PFX'ten yeniden yüklenmesi gerekir
            return new X509Certificate2(pfx, "", X509KeyStorageFlags.Exportable);
        }

        string ExpectedProof() =>
            Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(PairCode), Encoding.ASCII.GetBytes(Fingerprint)));

        /// <summary>Başarılıysa null, değilse hata metni döner.</summary>
        public string Start()
        {
            NewCode();
            try
            {
                _cert = LoadOrCreateCert();
                Fingerprint = Convert.ToHexString(SHA256.HashData(_cert.RawData));
            }
            catch (Exception ex) { return "Güvenlik sertifikası hazırlanamadı: " + ex.Message; }
            try
            {
                Directory.CreateDirectory(InboxDir);
                if (Directory.Exists(OutboxDir)) Directory.Delete(OutboxDir, true);
                Directory.CreateDirectory(OutboxDir);
            }
            catch { }

            try
            {
                _tcp = new TcpListener(DevMode.LocalBridge ? IPAddress.Loopback : IPAddress.Any, HttpPort);
                _tcp.Start();
                _ = Task.Run(AcceptLoop);
            }
            catch (Exception ex) { return "Sunucu açılamadı: " + ex.Message; }

            try
            {
                _udp = DevMode.LocalBridge ? new UdpClient(new IPEndPoint(IPAddress.Loopback, UdpPort)) : new UdpClient(UdpPort);
                _udp.EnableBroadcast = true;
                _ = Task.Run(UdpLoop);
            }
            catch { /* keşif çalışmazsa cihaz IP'yi elle girebilir */ }
            _sweep = new Timer(_ => { try { Sweep(); } catch { } }, null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
            return null;
        }

        // ---------- Kuyruk (PC -> cihaz) ----------
        static readonly Dictionary<string, string> Mimes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif",
            [".webp"] = "image/webp", [".bmp"] = "image/bmp", [".heic"] = "image/heic",
            [".mp4"] = "video/mp4", [".mkv"] = "video/x-matroska", [".mov"] = "video/quicktime",
            [".pdf"] = "application/pdf", [".txt"] = "text/plain", [".zip"] = "application/zip",
            [".mp3"] = "audio/mpeg", [".m4a"] = "audio/mp4", [".wav"] = "audio/wav", [".csv"] = "text/csv", [".tif"] = "image/tiff",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        };

        static string MimeOf(string name) =>
            Mimes.TryGetValue(System.IO.Path.GetExtension(name), out var m) ? m : "application/octet-stream";

        /// <summary>Dosyayı kopyalayıp eşleşmiş tüm cihazların kuyruğuna koyar (ağır olabilir: arka planda çağır).</summary>
        public void Enqueue(string src, IEnumerable<string> tokens = null) => Publish(System.IO.Path.GetFileName(src), dest => File.Copy(src, dest), tokens);

        public void EnqueueBytes(string name, byte[] data, IEnumerable<string> tokens = null) => Publish(name, dest => File.WriteAllBytes(dest, data), tokens);

        /// <summary>Metni cihaz(lar)a yollar. Eski cihaz sürümleri için aynı zamanda Metin_....txt dosyasıdır.</summary>
        public void EnqueueText(string text, IEnumerable<string> tokens) =>
            Publish("Metin_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt", dest => File.WriteAllText(dest, text, new UTF8Encoding(false)), tokens, text);

        void Publish(string name, Action<string> write, IEnumerable<string> tokens, string text = null, string conv = null, int convN = 0)
        {
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            List<Dev> targets;
            lock (_lock)
            {
                // tokens null ise eşleşmiş tüm cihazlar, değilse yalnızca seçilenler
                var only = tokens == null ? null : new HashSet<string>(tokens);
                targets = _devs.Values.Where(d => only == null || only.Contains(d.Token)).ToList();
            }
            if (targets.Count == 0) return;

            var dir = System.IO.Path.Combine(OutboxDir, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, name);
            write(path);
            long size = new FileInfo(path).Length;
            var sh = new SharedDir { Dir = dir, Refs = targets.Count };
            lock (_lock)
            {
                foreach (var d in targets)
                {
                    d.Queue.Add(new Offer { Id = Guid.NewGuid().ToString("N"), Name = name, Mime = MimeOf(name), Size = size, Path = path, S = sh, Text = text, Conv = conv, ConvN = convN });
                    foreach (var w in d.Waiters) w.TrySetResult(true);
                }
            }
        }

        // ---------- UDP keşif ----------
        async Task UdpLoop()
        {
            while (true)
            {
                try
                {
                    var r = await _udp.ReceiveAsync();
                    if (!Encoding.UTF8.GetString(r.Buffer).StartsWith("TESSA?")) continue;
                    var reply = Encoding.UTF8.GetBytes($"TESSA|{Environment.MachineName}|{HttpPort}");
                    await _udp.SendAsync(reply, reply.Length, r.RemoteEndPoint);
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { /* Windows'un ICMP kaynaklı geçici hataları */ }
                catch { }
            }
        }

        // ---------- HTTP ----------
        async Task AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = await _tcp.AcceptTcpClientAsync(); }
                catch { return; }
                _ = Task.Run(() => Handle(c));
            }
        }

        static async Task<string> ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            var one = new byte[1];
            while (true)
            {
                int n = await s.ReadAsync(one, 0, 1);
                if (n == 0) return sb.Length == 0 ? null : sb.ToString();
                if (one[0] == (byte)'\n') break;
                if (one[0] != (byte)'\r') sb.Append((char)one[0]);
                if (sb.Length > 16384) throw new IOException("başlık çok uzun");
            }
            return sb.ToString();
        }

        static async Task WriteHead(Stream s, int code, string status, string ctype, long len)
        {
            var h = $"HTTP/1.1 {code} {status}\r\nContent-Type: {ctype}\r\nContent-Length: {len}\r\nConnection: close\r\n\r\n";
            var b = Encoding.ASCII.GetBytes(h);
            await s.WriteAsync(b, 0, b.Length);
        }

        static async Task Reply(Stream s, int code, string status, string text, string ctype = "text/plain; charset=utf-8")
        {
            var body = Encoding.UTF8.GetBytes(text ?? "");
            await WriteHead(s, code, status, ctype, body.Length);
            await s.WriteAsync(body, 0, body.Length);
            await s.FlushAsync();
        }

        static string Q(string query, string key)
        {
            foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var i = part.IndexOf('=');
                if (i < 0) continue;
                if (part.Substring(0, i) == key) return Uri.UnescapeDataString(part.Substring(i + 1));
            }
            return "";
        }

        static readonly Dictionary<string, (string Name, DateTime At)> NetNames = new();

        /// <summary>
        /// Cihazın bağlandığı ağın adı (bu bağlantının PC tarafındaki IP'sine göre): Wi-Fi'da ağ adı, paylaşımda (Mobil etkin nokta)
        /// paylaşımın adı. Cihaz bunu durum kartında gösterir (Android ağ adını konum izni olmadan vermiyor). Bulunamazsa null.
        /// </summary>
        static string NetNameFor(EndPoint local)
        {
            if (local is not IPEndPoint ep) return null;
            var a = ep.Address.IsIPv4MappedToIPv6 ? ep.Address.MapToIPv4() : ep.Address;
            var ip = a.ToString();
            lock (NetNames) if (NetNames.TryGetValue(ip, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(1)) return c.Name;
            string name = null;
            try
            {
                if (ip == Hotspot.HostIp()) name = Hotspot.Config()?.Ssid;
                if (name == null)
                {
                    var host = global::Windows.Networking.Connectivity.NetworkInformation.GetHostNames()
                        .FirstOrDefault(h => h.IPInformation?.NetworkAdapter != null && h.CanonicalName == ip);
                    var id = host?.IPInformation.NetworkAdapter.NetworkAdapterId;
                    if (id != null)
                        name = global::Windows.Networking.Connectivity.NetworkInformation.GetConnectionProfiles()
                            .FirstOrDefault(p => p.NetworkAdapter?.NetworkAdapterId == id &&
                                p.GetNetworkConnectivityLevel() != global::Windows.Networking.Connectivity.NetworkConnectivityLevel.None)?.ProfileName; // adaptörde kayıtlı tüm ağlar döner: sadece bağlı olan
                }
            }
            catch { }
            if (string.IsNullOrWhiteSpace(name)) name = null;
            lock (NetNames) NetNames[ip] = (name, DateTime.UtcNow);
            return name;
        }

        async Task Handle(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.NoDelay = true;
                    using var ns = new SslStream(c.GetStream(), false);
                    using (var hs = new CancellationTokenSource(10000))
                    {
                        await ns.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                        {
                            ServerCertificate = _cert,
                            ClientCertificateRequired = false,
                            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        }, hs.Token);
                    }
                    var br = new BufferedStream(ns, 64 * 1024);

                    var first = await ReadLine(br);
                    if (string.IsNullOrEmpty(first)) return;
                    var parts = first.Split(' ');
                    if (parts.Length < 2) return;
                    var method = parts[0];
                    var target = parts[1];

                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    while (true)
                    {
                        var line = await ReadLine(br);
                        if (string.IsNullOrEmpty(line)) break;
                        var i = line.IndexOf(':');
                        if (i > 0) headers[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }

                    var qi = target.IndexOf('?');
                    var path = qi < 0 ? target : target.Substring(0, qi);
                    var query = qi < 0 ? "" : target.Substring(qi + 1);

                    if (path == "/ping") { await Reply(ns, 200, "OK", "tessa"); return; }

                    if (path == "/pair" && method == "POST")
                    {
                        if (PairCode.Length > 0 && string.Equals(Q(query, "proof"), ExpectedProof(), StringComparison.OrdinalIgnoreCase))
                        {
                            var token = Guid.NewGuid().ToString("N");
                            // Cihazın gönderdiği ad = model kodu (ör. SM-A546E). Sadece aynı cihazı tanımak ve kartta küçük yazı için.
                            var model = (Q(query, "name") ?? "").Trim();
                            bool rejected = false;
                            lock (_lock)
                            {
                                // Aynı cihaz yeniden eşleşiyor: eski kaydın yerine geçer, adı/ayarları korunur.
                                // Eski kayıtlarda Model yok: o zamanlar ad = model olarak yazılıyordu.
                                var old = model.Length == 0 ? null : _s.Devices.FirstOrDefault(x =>
                                    string.Equals(string.IsNullOrEmpty(x.Model) ? x.Name : x.Model, model, StringComparison.OrdinalIgnoreCase));
                                if (old == null && _s.Devices.Count >= MaxDevices) rejected = true;
                                else
                                {
                                    var nd = new PairedDevice { Token = token, Model = model, Name = old?.Name ?? NextDefaultName() };
                                    if (old != null)
                                    {
                                        nd.AutoSend = old.AutoSend; nd.W = old.W; nd.H = old.H;
                                        int at = _s.Devices.IndexOf(old);
                                        _s.Devices[at] = nd; // kartın yeri değişmesin
                                        _devs.Remove(old.Token);
                                    }
                                    else _s.Devices.Add(nd);
                                    _devs[token] = new Dev { Token = token, Name = nd.Name };
                                }
                            }
                            if (rejected)
                            {
                                await Reply(ns, 409, "Conflict", "En fazla " + MaxDevices + " cihaz; önce birini kaldır");
                                PairRejected?.Invoke(model);
                                return;
                            }
                            _s.Save();
                            NewCode();
                            var json = JsonSerializer.Serialize(new { token, pc = Environment.MachineName });
                            await Reply(ns, 200, "OK", json, "application/json");
                            Paired?.Invoke();
                        }
                        else
                        {
                            if (++_fails >= 5) NewCode(); // kaba kuvvete karşı kodu yenile
                            await Reply(ns, 403, "Forbidden", "kod yanlış");
                        }
                        return;
                    }

                    // buradan sonrası eşleşmiş cihaz ister
                    headers.TryGetValue("X-Token", out var tok);
                    Dev dev = null;
                    if (!string.IsNullOrEmpty(tok)) lock (_lock) _devs.TryGetValue(tok, out dev);
                    if (dev == null)
                    {
                        await Reply(ns, 401, "Unauthorized", "eşleşme yok");
                        return;
                    }

                    if (path == "/poll" && method == "GET")
                    {
                        Interlocked.Exchange(ref dev.LastPoll, DateTime.UtcNow.Ticks);
                        Offer[] snap;
                        TaskCompletionSource<bool> tcs = null;
                        lock (_lock)
                        {
                            snap = dev.Queue.ToArray();
                            if (snap.Length == 0)
                            {
                                tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                                dev.Waiters.Add(tcs);
                            }
                        }
                        if (tcs != null)
                        {
                            await Task.WhenAny(tcs.Task, Task.Delay(25000));
                            lock (_lock) { dev.Waiters.Remove(tcs); snap = dev.Queue.ToArray(); }
                        }
                        Interlocked.Exchange(ref dev.LastPoll, DateTime.UtcNow.Ticks);
                        var items = snap.Select(o => new { id = o.Id, name = o.Name, mime = o.Mime, size = o.Size, text = o.Text, conv = o.Conv, cn = o.ConvN, err = o.Err }).ToArray();
                        await Reply(ns, 200, "OK", JsonSerializer.Serialize(new { items, net = NetNameFor(c.Client.LocalEndPoint) }), "application/json");
                        return;
                    }

                    if (path.StartsWith("/file/") && method == "GET")
                    {
                        var id = path.Substring(6);
                        Offer o;
                        lock (_lock) o = dev.Queue.FirstOrDefault(x => x.Id == id);
                        if (o == null || !File.Exists(o.Path)) { await Reply(ns, 404, "Not Found", "yok"); return; }
                        using var fs = new FileStream(o.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
                        await WriteHead(ns, 200, "OK", "application/octet-stream", fs.Length);
                        Xfer xf = null;
                        if (fs.Length >= BigBytes)
                        {
                            xf = new Xfer { Id = o.Id, Name = o.Name, Total = fs.Length, Started = DateTime.UtcNow.Ticks };
                            lock (_lock) dev.X = xf;
                        }
                        try
                        {
                            var fbuf = new byte[65536];
                            int fn;
                            while ((fn = await fs.ReadAsync(fbuf, 0, fbuf.Length)) > 0)
                            {
                                await ns.WriteAsync(fbuf, 0, fn);
                                if (xf != null) xf.Done += fn;
                            }
                            await ns.FlushAsync();
                        }
                        catch
                        {
                            if (xf != null && xf.State == 1) { xf.State = 3; xf.Msg = "Bağlantı kesildi"; }
                            throw;
                        }
                        return;
                    }

                    if (path.StartsWith("/ack/") && method == "POST")
                    {
                        var id = path.Substring(5);
                        Offer o;
                        lock (_lock)
                        {
                            o = dev.Queue.FirstOrDefault(x => x.Id == id);
                            if (o != null) dev.Queue.Remove(o);
                            var ax = dev.X;
                            if (ax != null && ax.Id == id && !ax.Up)
                            {
                                if (ax.Done >= ax.Total) { ax.State = 2; ax.Msg = ""; }
                                else { ax.State = 3; ax.Msg = "Alıcı iptal etti"; }
                            }
                        }
                        if (o?.S != null && Interlocked.Decrement(ref o.S.Refs) <= 0)
                        {
                            try { Directory.Delete(o.S.Dir, true); } catch { }
                        }
                        await Reply(ns, 200, "OK", "tamam");
                        return;
                    }

                    // Cihazdan metin: PC panosuna kopyalanır. Eski PC sürümleri 404 verir, cihaz o zaman .txt dosyası yollar.
                    if (path == "/text" && method == "POST")
                    {
                        if (!headers.TryGetValue("Content-Length", out var tl) || !int.TryParse(tl, out var tlen) || tlen < 0)
                        {
                            await Reply(ns, 411, "Length Required", "uzunluk gerekli");
                            return;
                        }
                        if (tlen > MaxText) { await Reply(ns, 413, "Payload Too Large", "metin çok uzun"); return; }
                        var tb = new byte[tlen];
                        int got = 0;
                        while (got < tlen)
                        {
                            int n = await br.ReadAsync(tb, got, tlen - got);
                            if (n <= 0) throw new IOException("bağlantı kesildi");
                            got += n;
                        }
                        await Reply(ns, 200, "OK", "tamam");
                        TextReceived?.Invoke(Encoding.UTF8.GetString(tb), dev.Token);
                        return;
                    }

                    // Dönüştürme (Tessa Phone v21+): cihaz neyin yapılabildiğini sorar, dosyaları yollar, sonuç kuyruğa gelir.
                    // Eski PC sürümleri bu yolları bilmez (404): cihaz "PC'yi güncelle" der.
                    if (path == "/caps" && method == "GET")
                    {
                        var ids = await Converter.AvailableIdsAsync();
                        await Reply(ns, 200, "OK", JsonSerializer.Serialize(new { v = 1, targets = ids, max = Converter.MaxBytes }), "application/json");
                        return;
                    }

                    if (path == "/convert" && method == "POST")
                    {
                        await HandleConvert(ns, br, headers, query, dev);
                        return;
                    }

                    if (path == "/upload" && method == "POST")
                    {
                        if (!headers.TryGetValue("Content-Length", out var cl) || !long.TryParse(cl, out var len))
                        {
                            await Reply(ns, 411, "Length Required", "uzunluk gerekli");
                            return;
                        }
                        var name = Q(query, "name");
                        if (string.IsNullOrWhiteSpace(name)) name = "dosya_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                        Directory.CreateDirectory(InboxDir);
                        var dest = UniquePath(InboxDir, name);
                        var tmp = dest + ".part";
                        // pdf=1: cihaz "PDF olarak gönder" seçti. Parametre yoksa (eski sürümler) davranış aynı kalır.
                        bool wantPdf = Q(query, "pdf") == "1" && OfficePdf.IsOffice(name);
                        string work = null;
                        Xfer ux = null;
                        if (len >= BigBytes)
                        {
                            ux = new Xfer { Id = Guid.NewGuid().ToString("N"), Name = System.IO.Path.GetFileName(dest), Total = len, Up = true, Started = DateTime.UtcNow.Ticks };
                            lock (_lock) dev.X = ux;
                        }
                        try
                        {
                            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                            {
                                var buf = new byte[65536];
                                long left = len;
                                while (left > 0)
                                {
                                    int n = await br.ReadAsync(buf, 0, (int)Math.Min(buf.Length, left));
                                    if (n <= 0) throw new IOException("bağlantı kesildi");
                                    await fs.WriteAsync(buf, 0, n);
                                    left -= n;
                                    if (ux != null) ux.Done = len - left;
                                }
                            }
                            if (wantPdf)
                            {
                                // Orijinal gelen klasöre hiç girmez: temp'te çevrilir, gelen klasöre sadece PDF (ya da hata olursa orijinal) konur
                                work = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Tessa-pdf-" + Guid.NewGuid().ToString("N"));
                                Directory.CreateDirectory(work);
                                var src = System.IO.Path.Combine(work, System.IO.Path.GetFileName(dest));
                                File.Move(tmp, src);
                                dest = src;
                            }
                            else File.Move(tmp, dest);
                            if (ux != null) { ux.Done = ux.Total; ux.State = 2; }
                        }
                        catch
                        {
                            if (ux != null && ux.State == 1) { ux.State = 3; ux.Msg = "Alıcı iptal etti"; }
                            try { File.Delete(tmp); } catch { }
                            if (work != null) { try { Directory.Delete(work, true); } catch { } }
                            throw;
                        }
                        await Reply(ns, 200, "OK", "tamam");
                        if (wantPdf)
                        {
                            // Cihaz beklemesin: dönüşüm bağlantıdan bağımsız sürer
                            var src = dest; var w = work; var d0 = dev;
                            _ = Task.Run(async () => Received?.Invoke(await FinishIncomingPdf(d0, src, w, name), d0.Token));
                        }
                        else Received?.Invoke(dest, dev.Token);
                        return;
                    }

                    await Reply(ns, 404, "Not Found", "yok");
                }
                catch { /* bağlantı koptu vb.: sessizce geç */ }
            }
        }

        // ---------- Cihazdan dönüştürme istekleri ----------
        // Akış: cihaz her dosyayı POST /convert?job&i&n&name&to[&seçenekler] ile yollar; n'inci parça gelince dönüşüm başlar.
        // Sonuç PC'de hiçbir klasöre kaydedilmez: geçici klasörde üretilir, cihazın kuyruğuna conv=job ile eklenir (hata: err).
        // Ack gelmeyen sonuçlar ve yarım kalan yüklemeler 1 saat sonra silinir (Sweep); açılışta Converter.CleanTemp kalıntıları siler.

        class ConvJob
        {
            public string Id, Token, To, Dir;
            public int N;
            public ConvOptions O;
            public readonly Dictionary<int, string> Parts = new Dictionary<int, string>();
            public bool Started;
            public long Touched = DateTime.UtcNow.Ticks;
        }
        readonly Dictionary<string, ConvJob> _jobs = new Dictionary<string, ConvJob>();
        Timer _sweep;
        static readonly TimeSpan ConvKeep = TimeSpan.FromHours(1);

        /// <summary>(cihaz token'ı, mesaj) cihazın dönüştürme isteğinin durumu; kartta gösterilir (herhangi bir thread).</summary>
        public event Action<string, string> RemoteConvert;

        static ConvOptions OptsFrom(string query)
        {
            var o = new ConvOptions();
            var f = Q(query, "fmt"); if (f is "png" or "jpg") o.ImgFmt = f;
            if (int.TryParse(Q(query, "dpi"), out var dpi)) o.Dpi = Math.Clamp(dpi, 72, 600);
            if (int.TryParse(Q(query, "q"), out var q)) o.Quality = Math.Clamp(q, 10, 100);
            var r = Q(query, "resize"); if (r is "pct" or "px") o.Resize = r;
            if (int.TryParse(Q(query, "val"), out var v)) o.ResizeVal = Math.Clamp(v, 1, 20000);
            o.Pages = Q(query, "pages");
            o.CsvAll = Q(query, "all") == "1";
            return o;
        }

        static bool ValidJobId(string s) => s != null && s.Length is >= 8 and <= 64 && s.All(char.IsAsciiLetterOrDigit);

        async Task HandleConvert(Stream ns, Stream br, Dictionary<string, string> headers, string query, Dev dev)
        {
            if (!headers.TryGetValue("Content-Length", out var cl) || !long.TryParse(cl, out var len) || len < 0)
            {
                await Reply(ns, 411, "Length Required", "uzunluk gerekli");
                return;
            }
            if (len > Converter.MaxBytes) { await Reply(ns, 413, "Payload Too Large", "Dosya çok büyük (en fazla 2 GB)"); return; }
            // Gövdeyi okumadan reddedersek gönderen "bağlantı sıfırlandı" görür, mesajı okuyamaz: küçük gövde okunup atılır
            async Task Refuse(int code, string status, string msg)
            {
                if (len <= 8 * 1024 * 1024)
                {
                    try
                    {
                        var buf = new byte[65536];
                        long left = len;
                        while (left > 0)
                        {
                            int n = await br.ReadAsync(buf, 0, (int)Math.Min(buf.Length, left));
                            if (n <= 0) break;
                            left -= n;
                        }
                    }
                    catch { }
                }
                await Reply(ns, code, status, msg);
            }
            var id = Q(query, "job");
            int.TryParse(Q(query, "i"), out var pi);
            int.TryParse(Q(query, "n"), out var pn);
            var t = Converter.Find(Q(query, "to"));
            var name = System.IO.Path.GetFileName(Q(query, "name") ?? "");
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (!ValidJobId(id) || pn < 1 || pn > 50 || pi < 0 || pi >= pn || t == null || name.Trim('.', ' ').Length == 0)
            {
                await Refuse(400, "Bad Request", "Geçersiz istek");
                return;
            }
            var kind = Converter.KindOf(name);
            if (!t.Accepts(kind)) { await Refuse(422, "Unprocessable Entity", "Bu dosya türü bu dönüşüme uygun değil"); return; }
            if (kind == FileKind.Heic) await Converter.HasHeifAsync();
            var miss = Converter.Missing(t, kind);
            if (miss != null) { await Refuse(422, "Unprocessable Entity", "PC'de " + miss); return; }

            ConvJob j;
            bool bad = false;
            lock (_lock)
            {
                if (!_jobs.TryGetValue(id, out j))
                {
                    j = new ConvJob { Id = id, Token = dev.Token, To = t.Id, N = pn, O = OptsFrom(query), Dir = System.IO.Path.Combine(Converter.TempRoot, "dev-" + id) };
                    _jobs[id] = j;
                }
                else if (j.Token != dev.Token || j.N != pn || j.To != t.Id || j.Started) bad = true;
                if (!bad) j.Touched = DateTime.UtcNow.Ticks;
            }
            if (bad) { await Refuse(409, "Conflict", "Bu iş zaten başladı"); return; }

            var partDir = System.IO.Path.Combine(j.Dir, "in", pi.ToString());
            Directory.CreateDirectory(partDir);
            var dest = System.IO.Path.Combine(partDir, name);
            var tmp = dest + ".part";
            Xfer ux = null;
            if (len >= BigBytes)
            {
                ux = new Xfer { Id = Guid.NewGuid().ToString("N"), Name = name, Total = len, Up = true, Started = DateTime.UtcNow.Ticks };
                lock (_lock) dev.X = ux;
            }
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                {
                    var buf = new byte[65536];
                    long left = len;
                    while (left > 0)
                    {
                        int n = await br.ReadAsync(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) throw new IOException("bağlantı kesildi");
                        await fs.WriteAsync(buf, 0, n);
                        left -= n;
                        if (ux != null) ux.Done = len - left;
                    }
                }
                File.Move(tmp, dest, true);
                if (ux != null) { ux.Done = ux.Total; ux.State = 2; }
            }
            catch
            {
                if (ux != null && ux.State == 1) { ux.State = 3; ux.Msg = "Aktarım kesildi"; }
                try { File.Delete(tmp); } catch { }
                throw;
            }

            bool start = false;
            lock (_lock)
            {
                j.Parts[pi] = dest;
                j.Touched = DateTime.UtcNow.Ticks;
                if (j.Parts.Count == j.N && !j.Started) { j.Started = true; start = true; }
            }
            await Reply(ns, 200, "OK", JsonSerializer.Serialize(new { ok = true, started = start }), "application/json");
            if (start) _ = Task.Run(() => RunRemote(j, dev));
        }

        async Task RunRemote(ConvJob j, Dev dev)
        {
            RemoteConvert?.Invoke(dev.Token, "Dönüştürülüyor");
            var work = System.IO.Path.Combine(j.Dir, "out");
            try
            {
                var inputs = Enumerable.Range(0, j.N).Select(i => j.Parts[i]).ToList();
                var outs = await Converter.RunAsync(j.To, inputs, j.O, work, null, CancellationToken.None);
                outs = Converter.NameForDevice(outs, System.IO.Path.GetFileName(inputs[0]), work);
                foreach (var f in outs)
                {
                    var src = f;
                    Publish(System.IO.Path.GetFileName(f), d => File.Move(src, d), new[] { j.Token }, null, j.Id, outs.Count);
                }
                RemoteConvert?.Invoke(dev.Token, "Dönüştürüldü, gönderiliyor");
            }
            catch (Exception ex)
            {
                var msg = Converter.Friendly(ex);
                lock (_lock)
                {
                    if (_devs.TryGetValue(j.Token, out var d))
                    {
                        d.Queue.Add(new Offer { Id = Guid.NewGuid().ToString("N"), Name = "", Mime = "", Conv = j.Id, Err = msg });
                        foreach (var w in d.Waiters) w.TrySetResult(true);
                    }
                }
                RemoteConvert?.Invoke(dev.Token, "Dönüştürülemedi: " + msg);
            }
            finally
            {
                lock (_lock) _jobs.Remove(j.Id);
                Converter.DeleteDir(j.Dir);
            }
        }

        /// <summary>1 saattir alınmayan dönüştürme sonuçlarını ve yarım kalan yüklemeleri siler.</summary>
        void Sweep()
        {
            var cutoff = DateTime.UtcNow.Ticks - ConvKeep.Ticks;
            var dirs = new List<string>();
            lock (_lock)
            {
                foreach (var d in _devs.Values)
                    foreach (var o in d.Queue.Where(o => o.Conv != null && o.Created < cutoff).ToList())
                    {
                        d.Queue.Remove(o);
                        if (o.S != null && Interlocked.Decrement(ref o.S.Refs) <= 0) dirs.Add(o.S.Dir);
                    }
                foreach (var j in _jobs.Values.Where(j => !j.Started && j.Touched < cutoff).ToList())
                {
                    _jobs.Remove(j.Id);
                    dirs.Add(j.Dir);
                }
            }
            foreach (var d in dirs) Converter.DeleteDir(d);
        }

        /// <summary>
        /// Cihazdan "PDF olarak" gelen Office dosyasını çevirir; gelen klasöre sadece PDF konur.
        /// Hata olursa orijinal gelen klasöre taşınır ve PdfFailed tetiklenir. Dosya hiçbir durumda kaybolmaz.
        /// </summary>
        async Task<string> FinishIncomingPdf(Dev dev, string src, string work, string name)
        {
            lock (_lock) dev.PdfBusy++;
            bool safe = false; // true: dosya gelen klasöre ulaştı, temp silinebilir
            try
            {
                try
                {
                    var pdf = await OfficePdf.ConvertAsync(src, work);
                    var final = UniquePath(InboxDir, System.IO.Path.GetFileNameWithoutExtension(name) + ".pdf");
                    File.Move(pdf, final);
                    safe = true;
                    return final;
                }
                catch (Exception ex)
                {
                    var final = UniquePath(InboxDir, name);
                    File.Move(src, final);   // bu da olmazsa temp klasör silinmez, dosya orada kalır
                    safe = true;
                    PdfFailed?.Invoke(System.IO.Path.GetFileName(final), ex.Message);
                    return final;
                }
            }
            finally
            {
                lock (_lock) dev.PdfBusy--;
                if (safe) { try { Directory.Delete(work, true); } catch { } }
            }
        }

        public static string UniquePath(string dir, string name)
        {
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var p = System.IO.Path.Combine(dir, name);
            if (!File.Exists(p)) return p;
            var stem = System.IO.Path.GetFileNameWithoutExtension(name);
            var ext = System.IO.Path.GetExtension(name);
            for (int i = 2; ; i++)
            {
                p = System.IO.Path.Combine(dir, $"{stem} ({i}){ext}");
                if (!File.Exists(p)) return p;
            }
        }

        /// <summary>Ekranda gösterilecek yerel IPv4 adresleri (elle bağlanmak gerekirse).</summary>
        public static string LocalIps()
        {
            try
            {
                var list = new List<string>();
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork) list.Add(ua.Address.ToString());
                }
                return string.Join(", ", list.Take(2));
            }
            catch { return ""; }
        }
    }
}
