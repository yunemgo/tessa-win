using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Tessa
{
    /// <summary>Kullanıcıya olduğu gibi gösterilecek, anlaşılır Türkçe hata.</summary>
    public class ConvError : Exception { public ConvError(string m) : base(m) { } }

    public enum FileKind { Other, Word, Excel, Csv, Ppt, Pdf, Image, Heic, Video, Audio }

    /// <summary>Dönüştür sekmesinin ve cihazdan gelen dönüştürme isteklerinin (/convert) seçenekleri.</summary>
    public class ConvOptions
    {
        public string ImgFmt = "png";   // PDF -> resim: png | jpg
        public int Dpi = 150;           // PDF -> resim
        public int Quality = 85;        // JPG kalitesi (10-100)
        public string Resize = "none";  // none | pct | px
        public int ResizeVal = 100;     // yüzde ya da en uzun kenar (px)
        public string Pages = "";       // sayfa aralığı: "2-5, 7"
        public bool CsvAll;             // Excel -> CSV: tüm sayfalar ayrı
    }

    /// <summary>Bir dönüşüm hedefi. Multi: seçili dosyaların hepsi tek çıktı olur (birleştir, resimlerden PDF).</summary>
    public record ConvTarget(string Id, string Label, bool Multi, FileKind[] Kinds, int MinFiles = 1)
    {
        public bool Accepts(FileKind k) => Kinds.Contains(k);
    }

    /// <summary>
    /// Dönüşüm motoru. Arayüzden bağımsız (Bridge de kullanır). Ağır kütüphaneler sadece kendi dönüşümleri çalışınca yüklenir:
    /// Office (COM) iş bitince kapanır, PdfSharp sadece PdfTools çağrılınca yüklenir. Aynı anda tek dönüşüm (Gate).
    /// Çıktılar [work] klasörüne yazılır; son yerine taşımak çağıranın işi (Place).
    /// </summary>
    public static class Converter
    {
        public const long MaxBytes = 2L * 1024 * 1024 * 1024; // cihazdan dönüştürme isteği: dosya başına en fazla 2 GB
        static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        // Kapanışta süren ses/video dönüşümü düzgün iptal edilip beklenir (bkz. MediaAsync)
        static readonly CancellationTokenSource Exit = new CancellationTokenSource();
        static readonly List<Task> Running = new List<Task>();

        /// <summary>Uygulama kapanırken: süren dönüşümleri iptal eder, ses/video kodlayıcısı kapanana kadar en fazla [ms] bekler.</summary>
        public static void Shutdown(int ms = 8000)
        {
            try { Exit.Cancel(); } catch { }
            Task[] arr;
            lock (Running) arr = Running.ToArray();
            try { Task.WaitAll(arr, ms); } catch { }
        }

        static readonly FileKind[] Office3 = { FileKind.Word, FileKind.Excel, FileKind.Ppt };
        static readonly FileKind[] Imgs = { FileKind.Image, FileKind.Heic };
        static readonly FileKind[] Pdf1 = { FileKind.Pdf };

        public static readonly ConvTarget[] Targets =
        {
            new("pdf", "PDF", false, Office3),
            new("txt", "TXT", false, new[] { FileKind.Word }),
            new("csv", "CSV", false, new[] { FileKind.Excel }),
            new("xlsx", "Excel (XLSX)", false, new[] { FileKind.Csv }),
            new("docx", "Word (DOCX)", false, Pdf1),
            new("merge", "Birleştir", true, Pdf1, 2),
            new("split", "Sayfalara böl", false, Pdf1),
            new("range", "Sayfa aralığı", false, Pdf1),
            new("pdfimg", "Resim", false, Pdf1),
            new("jpg", "JPG", false, Imgs),
            new("png", "PNG", false, Imgs),
            new("bmp", "BMP", false, Imgs),
            new("resize", "Boyutlandır", false, Imgs),
            new("imgpdf", "Tek PDF", true, Imgs),
            new("mp3", "MP3", false, new[] { FileKind.Video, FileKind.Audio }),
            new("m4a", "M4A", false, new[] { FileKind.Video, FileKind.Audio }),
            new("wav", "WAV", false, new[] { FileKind.Audio }),
            new("v720", "720p'ye küçült", false, new[] { FileKind.Video }),
            new("v480", "480p'ye küçült", false, new[] { FileKind.Video }),
        };

        public static ConvTarget Find(string id) => Targets.FirstOrDefault(t => t.Id == id);

        public static FileKind KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".doc" or ".docx" or ".rtf" or ".odt" => FileKind.Word,
            ".xls" or ".xlsx" or ".xlsm" or ".ods" => FileKind.Excel,
            ".csv" => FileKind.Csv,
            ".ppt" or ".pptx" or ".odp" => FileKind.Ppt,
            ".pdf" => FileKind.Pdf,
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" or ".gif" or ".tif" or ".tiff" => FileKind.Image,
            ".heic" or ".heif" => FileKind.Heic,
            ".mp4" or ".mov" or ".m4v" or ".mkv" or ".avi" or ".wmv" or ".3gp" or ".webm" => FileKind.Video,
            ".mp3" or ".m4a" or ".wav" or ".wma" or ".aac" or ".flac" => FileKind.Audio,
            _ => FileKind.Other,
        };

        // ---------- Ne yapılabilir? ----------

        static bool? _heif;
        static readonly Dictionary<OfficePdf.App, bool> _office = new();

        public static bool HasOffice(OfficePdf.App a)
        {
            lock (_office)
            {
                if (!_office.TryGetValue(a, out var v)) _office[a] = v = OfficePdf.Has(a);
                return v;
            }
        }

        /// <summary>HEIC çözülebiliyor mu: Windows'ta HEIF resim çözücüsü ve HEVC video çözücüsü ikisi de gerekli. Bir kez bakılır.</summary>
        public static async Task<bool> HasHeifAsync()
        {
            if (_heif.HasValue) return _heif.Value;
            Used = true; // Media Foundation çözücü listesi de yüklenir (bkz. Used)
            bool ok = false;
            try
            {
                bool dec = BitmapDecoder.GetDecoderInformationEnumerator()
                    .Any(d => d.FileExtensions.Any(e => e.Equals(".heic", StringComparison.OrdinalIgnoreCase)));
                if (dec)
                {
                    var q = new Windows.Media.Core.CodecQuery();
                    var hevc = await q.FindAllAsync(Windows.Media.Core.CodecKind.Video, Windows.Media.Core.CodecCategory.Decoder,
                        Windows.Media.Core.CodecSubtypes.VideoFormatHevc);
                    ok = hevc.Count > 0;
                }
            }
            catch { }
            _heif = ok;
            return ok;
        }

        /// <summary>Bu dosya türü için bu hedefin bu PC'de yapılamama nedeni; yapılabiliyorsa null.</summary>
        public static string Missing(ConvTarget t, FileKind k)
        {
            if (t.Id is "pdf" or "txt" or "csv" or "xlsx" or "docx")
            {
                var app = t.Id switch
                {
                    "txt" or "docx" => OfficePdf.App.Word,
                    "csv" or "xlsx" => OfficePdf.App.Excel,
                    _ => k == FileKind.Word ? OfficePdf.App.Word : k == FileKind.Ppt ? OfficePdf.App.PowerPoint : OfficePdf.App.Excel,
                };
                if (!HasOffice(app)) return "Microsoft Office gerekli";
            }
            if (k == FileKind.Heic && _heif == false) return "HEIF ve HEVC uzantıları gerekli";
            return null;
        }

        /// <summary>Bu PC'nin yapabildiği hedefler (cihaza /caps ile bildirilir). Bir hedef, kabul ettiği türlerden en az biri için yapılabiliyorsa listededir.</summary>
        public static async Task<List<string>> AvailableIdsAsync()
        {
            await HasHeifAsync();
            return Targets.Where(t => t.Kinds.Any(k => Missing(t, k) == null)).Select(t => t.Id).ToList();
        }

        // ---------- Çalıştırma ----------

        /// <summary>
        /// Bu oturumda dönüştürücü çalıştı mı. Windows'un PDF/video/resim bileşenleri GPU sürücüsünü (D3D11) yükler; sürecin
        /// normal çıkışında (DLL kapanış kodu) Intel sürücüsü sonsuz döngüye girip süreç sonlandırılamaz hâlde kaldı (ölçüldü:
        /// tek thread, bir çekirdek %100). Bu yüzden App.OnExit, dönüştürücü kullanıldıysa her şeyi kaydettikten sonra
        /// süreci TerminateProcess ile bitirir (DLL kapanış kodu çalışmaz).
        /// </summary>
        public static volatile bool Used;

        /// <summary>
        /// Dönüşümü yapar, üretilen dosyaların yollarını döner (hepsi [work] içinde). progress: 0..1, -1 = belirsiz.
        /// Arka plan thread'inden çağır (Task.Run). Aynı anda tek dönüşüm çalışır, diğerleri sırada bekler.
        /// </summary>
        public static async Task<List<string>> RunAsync(string id, IList<string> inputs, ConvOptions o, string work, Action<double> progress, CancellationToken ct)
        {
            Used = true;
            progress ??= _ => { };
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, Exit.Token);
            ct = linked.Token;
            var t = Find(id) ?? throw new ConvError("Bilinmeyen dönüşüm");
            if (inputs.Count == 0) throw new ConvError("Dosya yok");
            if (inputs.Count < t.MinFiles) throw new ConvError($"En az {t.MinFiles} dosya gerekli");
            foreach (var f in inputs)
            {
                if (!File.Exists(f)) throw new ConvError("Dosya bulunamadı: " + Path.GetFileName(f));
                var k = KindOf(f);
                if (!t.Accepts(k)) throw new ConvError("Bu dosya türü bu dönüşüme uygun değil: " + Path.GetFileName(f));
                if (k == FileKind.Heic) await HasHeifAsync();
                var miss = Missing(t, k);
                if (miss != null) throw new ConvError(miss);
            }
            Directory.CreateDirectory(work);
            await Gate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var src = inputs[0];
                switch (id)
                {
                    case "pdf": progress(-1); return One(await OfficePdf.ConvertAsync(src, work, ct));
                    case "txt": progress(-1); return One(await OfficePdf.WordToTxtAsync(src, work, ct));
                    case "csv": progress(-1); return await OfficePdf.ExcelToCsvAsync(src, work, o.CsvAll, ct);
                    case "xlsx": progress(-1); return One(await OfficePdf.CsvToExcelAsync(src, work, ct));
                    case "docx": progress(-1); return One(await OfficePdf.PdfToWordAsync(src, work, ct));
                    case "merge": return One(PdfTools.Merge(inputs, work, progress, ct));
                    case "split": return PdfTools.Split(src, work, progress, ct);
                    case "range": return One(PdfTools.Range(src, o.Pages, work, ct));
                    case "pdfimg": return await PdfToImagesAsync(src, o, work, progress, ct);
                    case "jpg": case "png": case "bmp": case "resize":
                        return One(await ImageAsync(src, id == "resize" ? SameFormat(src) : id, o, work, ct));
                    case "imgpdf": return One(await PdfTools.ImagesToPdfAsync(inputs, o, work, progress, ct));
                    case "mp3": case "m4a": case "wav": case "v720": case "v480":
                        return One(await MediaAsync(src, id, work, progress, ct));
                }
                throw new ConvError("Bilinmeyen dönüşüm");
            }
            finally { Gate.Release(); }
        }

        static List<string> One(string p) => new List<string> { p };

        /// <summary>Kullanıcıya gösterilecek hata metni.</summary>
        public static string Friendly(Exception ex)
        {
            if (ex is AggregateException ag && ag.InnerException != null) ex = ag.InnerException;
            return ex switch
            {
                ConvError => ex.Message,
                OperationCanceledException => "İptal edildi",
                TimeoutException => "Zaman aşımı: işlem çok uzun sürdü",
                UnauthorizedAccessException => "Dosyaya ya da klasöre erişim izni yok",
                FileNotFoundException => "Dosya bulunamadı",
                IOException io when (io.HResult & 0xFFFF) is 32 or 33 => "Dosya başka bir programda açık",
                IOException io when (io.HResult & 0xFFFF) is 112 => "Diskte yeterli yer yok",
                IOException => "Dosya okunamadı ya da yazılamadı: " + ex.Message,
                _ => "Dönüştürülemedi: " + ex.Message,
            };
        }

        // ---------- Resim (Windows Imaging) ----------

        /// <summary>"Boyutlandır": aynı biçimde kaydet. WEBP/HEIC yazılamıyor: JPG olur.</summary>
        static string SameFormat(string src) => Path.GetExtension(src).ToLowerInvariant() switch
        {
            ".png" => "png", ".bmp" => "bmp", ".gif" => "gif", ".tif" or ".tiff" => "tiff",
            _ => "jpg",
        };

        static Guid EncoderId(string fmt) => fmt switch
        {
            "png" => BitmapEncoder.PngEncoderId,
            "bmp" => BitmapEncoder.BmpEncoderId,
            "gif" => BitmapEncoder.GifEncoderId,
            "tiff" => BitmapEncoder.TiffEncoderId,
            _ => BitmapEncoder.JpegEncoderId,
        };

        /// <summary>Çözülmüş resim: BGRA8, düz (premultiplied değil) alfa, EXIF yönü uygulanmış.</summary>
        public class Pixels { public byte[] Data; public uint W, H; public double Dpi; }

        /// <summary>Resmi okur; scale: o'ya göre (yüzde / en uzun kenar). maxLong > 0 ise en uzun kenar en fazla bu kadar olur.</summary>
        public static async Task<Pixels> LoadAsync(string path, ConvOptions o, uint maxLong = 0)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            BitmapDecoder dec;
            try { dec = await BitmapDecoder.CreateAsync(fs.AsRandomAccessStream()); }
            catch
            {
                if (KindOf(path) == FileKind.Heic) throw new ConvError("HEIC açılamadı: HEIF ve HEVC uzantıları gerekli");
                throw new ConvError("Resim açılamadı (biçim desteklenmiyor ya da dosya bozuk)");
            }
            uint ow = dec.OrientedPixelWidth, oh = dec.OrientedPixelHeight;
            double s = 1;
            if (o != null && o.Resize == "pct" && o.ResizeVal > 0) s = Math.Min(o.ResizeVal, 400) / 100.0;
            else if (o != null && o.Resize == "px" && o.ResizeVal > 0) s = (double)o.ResizeVal / Math.Max(ow, oh);
            if (maxLong > 0 && Math.Max(ow, oh) * s > maxLong) s = (double)maxLong / Math.Max(ow, oh);
            uint sw = Math.Max(1, (uint)Math.Round(dec.PixelWidth * s)), sh = Math.Max(1, (uint)Math.Round(dec.PixelHeight * s));
            if ((ulong)sw * sh > 400_000_000UL) throw new ConvError("Resim çok büyük");
            var tr = new BitmapTransform { ScaledWidth = sw, ScaledHeight = sh, InterpolationMode = BitmapInterpolationMode.Fant };
            PixelDataProvider pd;
            try
            {
                pd = await dec.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, tr,
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
            }
            catch { throw new ConvError("Resim çözülemedi"); }
            var data = pd.DetachPixelData();
            bool rotated = dec.OrientedPixelWidth != dec.PixelWidth || dec.OrientedPixelHeight != dec.PixelHeight;
            uint w = rotated ? sh : sw, h = rotated ? sw : sh;
            if ((ulong)w * h * 4 != (ulong)data.Length) { w = sw; h = sh; } // kare resimde yön değişse de boyut aynı
            return new Pixels { Data = data, W = w, H = h, Dpi = dec.DpiX > 1 ? dec.DpiX : 96 };
        }

        /// <summary>Saydam pikselleri beyaz zeminle birleştirir (JPG/BMP saydamlık tutmaz; siyah çıkmasın).</summary>
        public static void Flatten(byte[] d)
        {
            for (int i = 0; i < d.Length; i += 4)
            {
                int a = d[i + 3];
                if (a == 255) continue;
                int inv = 255 - a;
                d[i] = (byte)((d[i] * a + 255 * inv) / 255);
                d[i + 1] = (byte)((d[i + 1] * a + 255 * inv) / 255);
                d[i + 2] = (byte)((d[i + 2] * a + 255 * inv) / 255);
                d[i + 3] = 255;
            }
        }

        public static async Task SaveAsync(Pixels px, string fmt, int quality, Stream outStream)
        {
            bool alpha = fmt is "png" or "tiff" or "gif";
            if (!alpha) Flatten(px.Data);
            var props = new BitmapPropertySet();
            if (fmt == "jpg") props.Add("ImageQuality", new BitmapTypedValue(Math.Clamp(quality, 10, 100) / 100f, Windows.Foundation.PropertyType.Single));
            var enc = await BitmapEncoder.CreateAsync(EncoderId(fmt), outStream.AsRandomAccessStream(), props);
            enc.SetPixelData(BitmapPixelFormat.Bgra8, alpha ? BitmapAlphaMode.Straight : BitmapAlphaMode.Ignore, px.W, px.H, px.Dpi, px.Dpi, px.Data);
            await enc.FlushAsync();
        }

        static async Task<string> ImageAsync(string src, string fmt, ConvOptions o, string work, CancellationToken ct)
        {
            var px = await LoadAsync(src, o);
            ct.ThrowIfCancellationRequested();
            var ext = fmt == "tiff" ? ".tif" : "." + fmt;
            var dst = Path.Combine(work, Path.GetFileNameWithoutExtension(src) + ext);
            using (var fs = new FileStream(dst, FileMode.Create, FileAccess.ReadWrite))
                await SaveAsync(px, fmt, o.Quality, fs);
            return dst;
        }

        // ---------- PDF -> resim (Windows.Data.Pdf) ----------

        static async Task<List<string>> PdfToImagesAsync(string src, ConvOptions o, string work, Action<double> progress, CancellationToken ct)
        {
            var sf = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(src));
            global::Windows.Data.Pdf.PdfDocument doc;
            try { doc = await global::Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(sf); }
            catch (Exception ex) when ((uint)ex.HResult == 0x8007052B || ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
            { throw new ConvError("PDF parola korumalı"); }
            catch { throw new ConvError("PDF açılamadı (bozuk olabilir)"); }
            bool jpg = o.ImgFmt == "jpg";
            int dpi = Math.Clamp(o.Dpi, 72, 600);
            uint n = doc.PageCount;
            var stem = Path.GetFileNameWithoutExtension(src);
            int digits = n.ToString().Length;
            var outs = new List<string>();
            for (uint i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var page = doc.GetPage(i);
                var opt = new global::Windows.Data.Pdf.PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Clamp(page.Size.Width * dpi / 96.0, 16, 12000),
                    BitmapEncoderId = jpg ? BitmapEncoder.JpegEncoderId : BitmapEncoder.PngEncoderId,
                };
                var dst = Path.Combine(work, $"{stem}_s{(i + 1).ToString().PadLeft(digits, '0')}{(jpg ? ".jpg" : ".png")}");
                using (var fs = new FileStream(dst, FileMode.Create, FileAccess.ReadWrite))
                    await page.RenderToStreamAsync(fs.AsRandomAccessStream(), opt);
                outs.Add(dst);
                progress((i + 1) / (double)n);
            }
            if (outs.Count == 0) throw new ConvError("PDF'te sayfa yok");
            return outs;
        }

        // ---------- Ses / video (Windows MediaTranscoder) ----------

        static async Task<string> MediaAsync(string src, string id, string work, Action<double> progress, CancellationToken ct)
        {
            var sf = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(src));
            MediaEncodingProfile prof;
            string ext;
            switch (id)
            {
                case "mp3": prof = MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High); ext = ".mp3"; break;
                case "m4a": prof = MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High); ext = ".m4a"; break;
                case "wav": prof = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High); ext = ".wav"; break;
                default:
                    {
                        ext = ".mp4";
                        uint target = id == "v720" ? 720u : 480u;
                        MediaEncodingProfile srcProf;
                        try { srcProf = await MediaEncodingProfile.CreateFromFileAsync(sf); }
                        catch { throw new ConvError("Bu video Windows tarafından açılamadı"); }
                        var v = srcProf.Video;
                        if (v == null || v.Width == 0 || v.Height == 0) throw new ConvError("Dosyada görüntü yok");
                        uint shortSide = Math.Min(v.Width, v.Height);
                        if (shortSide <= target) throw new ConvError($"Video zaten {target}p ya da daha küçük");
                        double s = (double)target / shortSide;
                        prof = MediaEncodingProfile.CreateMp4(id == "v720" ? VideoEncodingQuality.HD720p : VideoEncodingQuality.Wvga);
                        prof.Video.Width = Even(v.Width * s);
                        prof.Video.Height = Even(v.Height * s);
                        prof.Video.Bitrate = id == "v720" ? 2_500_000u : 1_200_000u;
                        if (v.FrameRate.Numerator > 0 && v.FrameRate.Denominator > 0)
                        {
                            prof.Video.FrameRate.Numerator = v.FrameRate.Numerator;
                            prof.Video.FrameRate.Denominator = v.FrameRate.Denominator;
                        }
                        if (srcProf.Audio == null) prof.Audio = null;
                        break;
                    }
            }
            var dst = Path.Combine(work, Path.GetFileNameWithoutExtension(src) + ext);
            var folder = await StorageFolder.GetFolderFromPathAsync(work);
            var df = await folder.CreateFileAsync(Path.GetFileName(dst), CreationCollisionOption.ReplaceExisting);
            // Donanım hızlandırma kapalı: GPU kodlayıcısıyla (iptal + başka oturum) süreç çıkışta sürücüde takılı, sonlandırılamaz kaldı (ölçüldü)
            var tr = new MediaTranscoder { HardwareAccelerationEnabled = false };
            PrepareTranscodeResult prep;
            try { prep = await tr.PrepareFileTranscodeAsync(sf, df, prof); }
            catch { throw new ConvError("Bu dosya Windows tarafından açılamadı"); }
            if (!prep.CanTranscode)
                throw new ConvError(prep.FailureReason switch
                {
                    TranscodeFailureReason.CodecNotFound => "Bu dosyanın biçimi için Windows'ta çözücü yok",
                    TranscodeFailureReason.InvalidProfile => "Bu dönüşüm bu dosyada yapılamıyor",
                    _ => "Bu dosya dönüştürülemiyor",
                });
            var op = prep.TranscodeAsync();
            op.Progress = (a, v) => progress(Math.Clamp(v / 100.0, 0, 1));
            // İptalde AsTask(ct) hemen döner ama Media Foundation (GPU kodlayıcı) arkada kapanmaya devam eder; bu sırada süreç
            // çıkarsa sürücüde takılı, sonlandırılamayan süreç kalıyor (ölçüldü). Bu yüzden iptalde işlemin gerçekten bitmesi beklenir.
            var done = new TaskCompletionSource<global::Windows.Foundation.AsyncStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
            op.Completed = (a, st) => done.TrySetResult(st);
            global::Windows.Foundation.AsyncStatus status;
            using (ct.Register(() => { try { op.Cancel(); } catch { } }))
            {
                lock (Running) Running.Add(done.Task);
                try { status = await done.Task; }
                finally { lock (Running) Running.Remove(done.Task); }
            }
            if (status == global::Windows.Foundation.AsyncStatus.Canceled) throw new OperationCanceledException(ct);
            if (status != global::Windows.Foundation.AsyncStatus.Completed)
            {
                if (id is "mp3" or "m4a" or "wav") throw new ConvError("Dönüştürülemedi (dosyada ses olmayabilir)");
                throw new ConvError("Video dönüştürülemedi");
            }
            if (!File.Exists(dst) || new FileInfo(dst).Length == 0) throw new ConvError("Çıktı oluşmadı");
            return dst;
        }

        static uint Even(double v) => Math.Max(2u, (uint)Math.Round(v / 2) * 2);

        // ---------- Geçici dosyalar ve çıktının yeri ----------

        /// <summary>Dönüşümlerin geçici kökü (%TEMP%\Tessa-conv). Test modunda ayrı.</summary>
        public static string TempRoot => Path.Combine(Path.GetTempPath(), DevMode.On ? "Tessa-conv-dev" : "Tessa-conv");

        public static string NewWork()
        {
            var w = Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(w);
            return w;
        }

        public static void DeleteDir(string d)
        {
            if (string.IsNullOrEmpty(d)) return;
            try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
        }

        /// <summary>Açılışta: önceki oturumlardan kalan geçici dönüşüm klasörlerini siler (arka planda çağır).</summary>
        public static void CleanTemp()
        {
            try
            {
                if (!Directory.Exists(TempRoot)) return;
                // Sadece bu oturumdan önce oluşturulanlar: açılıştan sonra başlamış bir dönüşümün klasörüne dokunma
                var start = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
                foreach (var d in Directory.GetDirectories(TempRoot))
                    if (Directory.GetCreationTimeUtc(d) < start) DeleteDir(d);
                foreach (var f in Directory.GetFiles(TempRoot))
                    if (File.GetCreationTimeUtc(f) < start) { try { File.Delete(f); } catch { } }
            }
            catch { }
        }

        static bool Writable(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                var p = Path.Combine(dir, ".tessa-" + Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(p, Array.Empty<byte>());
                File.Delete(p);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Üretilen dosyaları yerine taşır: tek çıktı "&lt;ad&gt;_donusturuldu.&lt;uzantı&gt;", birden çok çıktı "&lt;ad&gt;_donusturuldu" klasörü.
        /// Aynı ad varsa numara eklenir. toFolder ya da kaynak klasör yazılamıyorsa Belgeler\Tessa\Dönüştürülenler. Son yolu döner.
        /// </summary>
        public static string Place(List<string> outs, string firstInput, bool toFolder)
        {
            var dir = toFolder ? null : Path.GetDirectoryName(Path.GetFullPath(firstInput));
            if (!Writable(dir))
            {
                dir = Settings.ConvertDir;
                Directory.CreateDirectory(dir);
            }
            var stem = Path.GetFileNameWithoutExtension(firstInput) + "_donusturuldu";
            if (outs.Count == 1)
            {
                var dst = BridgeServer.UniquePath(dir, stem + Path.GetExtension(outs[0]));
                File.Move(outs[0], dst);
                return dst;
            }
            var folder = Path.Combine(dir, stem);
            for (int i = 2; Directory.Exists(folder) || File.Exists(folder); i++) folder = Path.Combine(dir, $"{stem} ({i})");
            Directory.CreateDirectory(folder);
            foreach (var o in outs) File.Move(o, BridgeServer.UniquePath(folder, Path.GetFileName(o)));
            return folder;
        }

        /// <summary>Cihaza geri gönderilecek çıktılar: tek dosya "&lt;ad&gt;_donusturuldu.&lt;uzantı&gt;"; 20'den fazla dosya tek zip.</summary>
        public static List<string> NameForDevice(List<string> outs, string firstName, string work)
        {
            var stem = Path.GetFileNameWithoutExtension(firstName) + "_donusturuldu";
            foreach (var c in Path.GetInvalidFileNameChars()) stem = stem.Replace(c, '_');
            if (outs.Count == 1)
            {
                var dst = Path.Combine(Path.GetDirectoryName(outs[0]), stem + Path.GetExtension(outs[0]));
                if (!string.Equals(dst, outs[0], StringComparison.OrdinalIgnoreCase)) File.Move(outs[0], dst, true);
                return One(dst);
            }
            if (outs.Count <= 20) return outs;
            var zip = Path.Combine(work, stem + ".zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                foreach (var o in outs) z.CreateEntryFromFile(o, Path.GetFileName(o), CompressionLevel.Fastest);
            return One(zip);
        }

        /// <summary>xlsx'te görünen sayfa sayısı (zip içinden, Excel'i açmadan). .xls ve okunamayan dosyada -1.</summary>
        public static int SheetCount(string path)
        {
            try
            {
                if (!Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase) &&
                    !Path.GetExtension(path).Equals(".xlsm", StringComparison.OrdinalIgnoreCase)) return -1;
                using var z = ZipFile.OpenRead(path);
                return z.Entries.Count(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml"));
            }
            catch { return -1; }
        }
    }
}
