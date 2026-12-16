using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace Tessa
{
    /// <summary>
    /// Microsoft Office COM otomasyonu: Word / PowerPoint / Excel dosyalarını PDF'e çevirir, ayrıca Dönüştür sekmesinin
    /// Office işlemleri (Word -> TXT, Excel -> CSV, CSV -> Excel, PDF -> Word).
    /// - Office görünmeden çalışır; her iş kendi STA thread'inde ve sırayla yapılır. Office sadece iş sırasında açıktır.
    /// - İş bitince COM nesneleri serbest bırakılır; Tessa'nın başlattığı Office süreci kapanmazsa sonlandırılır (hayalet süreç kalmaz).
    /// - Kullanıcının zaten açık Office belgeleri varsa o Office'e "Quit" denmez, sadece bizim belgemiz kapatılır.
    /// - Parola korumalı dosyada sahte parola verilir: Office görünmez bir parola penceresinde takılmak yerine hata verir.
    /// Hata olursa exception fırlatır.
    /// </summary>
    public static class OfficePdf
    {
        public enum App { None, Word, PowerPoint, Excel }

        static readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);
        const int TimeoutMs = 120_000;
        const string FakePassword = "tessa-yanlis-parola";

        public static App AppOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".doc" or ".docx" or ".rtf" or ".odt" => App.Word,
            ".ppt" or ".pptx" or ".odp" => App.PowerPoint,
            ".xls" or ".xlsx" or ".xlsm" or ".ods" or ".csv" => App.Excel,
            _ => App.None,
        };

        /// <summary>Cihaza "PDF olarak gönder" sorusunun sorulduğu Office türleri (eski davranış: sadece bu altı uzantı).</summary>
        public static bool IsOffice(string path) => Path.GetExtension(path).ToLowerInvariant() is
            ".doc" or ".docx" or ".ppt" or ".pptx" or ".xls" or ".xlsx";

        static string ProgId(App a) => a switch { App.Word => "Word.Application", App.PowerPoint => "PowerPoint.Application", _ => "Excel.Application" };
        static string ExeName(App a) => a switch { App.Word => "WINWORD", App.PowerPoint => "POWERPNT", _ => "EXCEL" };

        /// <summary>O Office uygulaması kurulu mu (kayıt defterinde ProgID var mı; Office'i başlatmaz).</summary>
        public static bool Has(App a)
        {
            if (a == App.None) return false;
            try { return Type.GetTypeFromProgID(ProgId(a)) != null; } catch { return false; }
        }

        /// <summary>
        /// [src]'yi PDF'e çevirir; PDF, [outDir] içinde "&lt;ad&gt;.pdf" olarak oluşur ve yolu döner.
        /// [outDir] çağıranın temp klasörüdür, işi bitince o siler.
        /// </summary>
        public static async Task<string> ConvertAsync(string src, string outDir, CancellationToken ct = default)
        {
            var kind = AppOf(src);
            if (kind == App.None || Path.GetExtension(src).Equals(".csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Office dosyası değil");
            var pdf = Path.Combine(outDir, Path.GetFileNameWithoutExtension(src) + ".pdf");
            var full = Path.GetFullPath(src);
            await RunAsync(kind, app =>
            {
                switch (kind)
                {
                    case App.Word: WithWordDoc((object)app, full, false, doc => doc.ExportAsFixedFormat(pdf, 17)); break; // wdExportFormatPDF
                    case App.PowerPoint: PowerPoint(app, full, pdf); break;
                    default: WithWorkbook((object)app, full, false, wb => wb.ExportAsFixedFormat(0, pdf)); break;      // xlTypePDF
                }
            }, TimeoutMs, ct);
            return Check(pdf);
        }

        /// <summary>Word belgesi -> UTF-8 düz metin.</summary>
        public static async Task<string> WordToTxtAsync(string src, string outDir, CancellationToken ct)
        {
            var txt = Path.Combine(outDir, Path.GetFileNameWithoutExtension(src) + ".txt");
            var full = Path.GetFullPath(src);
            // SaveAs2(FileName, FileFormat: wdFormatText = 2, Encoding: 65001 UTF-8)
            await RunAsync(App.Word, app => WithWordDoc((object)app, full, false, doc => doc.SaveAs2(FileName: txt, FileFormat: 2, Encoding: 65001)), TimeoutMs, ct);
            return Check(txt);
        }

        /// <summary>PDF -> Word (docx). Word'ün kendi "PDF'i düzenlenebilir belgeye çevir" özelliği; taranmış PDF'te sonuç kötü olabilir.</summary>
        public static async Task<string> PdfToWordAsync(string src, string outDir, CancellationToken ct)
        {
            var docx = Path.Combine(outDir, Path.GetFileNameWithoutExtension(src) + ".docx");
            var full = Path.GetFullPath(src);
            await RunAsync(App.Word, app =>
            {
                string ver = null;
                try { ver = (string)app.Version; } catch { }
                var undo = SuppressPdfWarning(ver);
                try { WithWordDoc((object)app, full, true, doc => doc.SaveAs2(FileName: docx, FileFormat: 16)); } // wdFormatDocumentDefault
                finally { RestorePdfWarning(undo); }
            }, 300_000, ct); // büyük PDF'te Word'ün yeniden dizmesi uzun sürebilir
            return Check(docx);
        }

        /// <summary>
        /// Excel -> CSV (UTF-8). all = false: sadece etkin sayfa (&lt;ad&gt;.csv); true: görünür her sayfa ayrı (&lt;ad&gt;_&lt;sayfa&gt;.csv).
        /// Ayraç Windows bölge ayarındaki liste ayracıdır (Türkçe'de ";"), Excel bu dosyayı çift tıkla doğru açar.
        /// </summary>
        public static async Task<List<string>> ExcelToCsvAsync(string src, string outDir, bool all, CancellationToken ct)
        {
            var stem = Path.GetFileNameWithoutExtension(src);
            var full = Path.GetFullPath(src);
            var outs = new List<string>();
            await RunAsync(App.Excel, app => WithWorkbook((object)app, full, false, wb =>
            {
                if (!all)
                {
                    var p = Path.Combine(outDir, stem + ".csv");
                    SaveSheetCsv(app, wb.ActiveSheet, p);
                    outs.Add(p);
                    return;
                }
                dynamic sheets = wb.Worksheets;
                try
                {
                    int n = sheets.Count;
                    var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 1; i <= n; i++)
                    {
                        dynamic ws = sheets.Item(i);
                        try
                        {
                            if ((int)ws.Visible != -1) continue; // gizli sayfalar atlanır (xlSheetVisible = -1)
                            var name = Safe(stem + "_" + (string)ws.Name);
                            var fn = name;
                            for (int k = 2; !used.Add(fn); k++) fn = name + "_" + k;
                            var p = Path.Combine(outDir, fn + ".csv");
                            SaveSheetCsv(app, ws, p);
                            outs.Add(p);
                        }
                        finally { Release(ws); }
                    }
                }
                finally { Release(sheets); }
            }), TimeoutMs, ct);
            if (outs.Count == 0) throw new ConvError("Görünür sayfa yok");
            foreach (var o in outs) Check(o);
            return outs;
        }

        /// <summary>CSV -> Excel (xlsx). Ayraç bölge ayarına göre okunur (Local).</summary>
        public static async Task<string> CsvToExcelAsync(string src, string outDir, CancellationToken ct)
        {
            var xlsx = Path.Combine(outDir, Path.GetFileNameWithoutExtension(src) + ".xlsx");
            var full = Path.GetFullPath(src);
            await RunAsync(App.Excel, app => WithWorkbook((object)app, full, true, wb => wb.SaveAs(Filename: xlsx, FileFormat: 51)), TimeoutMs, ct); // xlOpenXMLWorkbook
            return Check(xlsx);
        }

        static string Check(string p)
        {
            if (!File.Exists(p) || new FileInfo(p).Length == 0) throw new ConvError("Office dosyayı oluşturamadı");
            return p;
        }

        static string Safe(string n)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n.Trim();
        }

        // ---------- Çalıştırma ----------

        /// <summary>Office'i ayrı STA thread'inde başlatıp [work]'ü çalıştırır. İptal ya da zaman aşımında bizim Office sürecimiz sonlandırılır.</summary>
        static async Task RunAsync(App kind, Action<dynamic> work, int timeoutMs, CancellationToken ct)
        {
            var type = Type.GetTypeFromProgID(ProgId(kind)) ?? throw new ConvError("Microsoft Office kurulu değil");
            await _one.WaitAsync(ct);
            try { await Task.Run(() => RunSta(type, kind, work, timeoutMs, ct)); }
            finally { _one.Release(); }
        }

        static void RunSta(Type type, App kind, Action<dynamic> work, int timeoutMs, CancellationToken ct)
        {
            var exe = ExeName(kind);
            var before = new HashSet<int>(Process.GetProcessesByName(exe).Select(p => p.Id));
            var mine = new List<int>();
            Exception err = null;
            var t = new Thread(() =>
            {
                dynamic app = null;
                try
                {
                    app = Activator.CreateInstance(type);
                    // Office'i başlattığımız an yeni çıkan süreç bizimdir (zaten açık bir Office'e bağlandıysak liste boş kalır)
                    lock (mine) mine.AddRange(Process.GetProcessesByName(exe).Select(p => p.Id).Where(id => !before.Contains(id)));
                    work(app);
                }
                catch (Exception ex) { err = ex; }
                finally
                {
                    Release(app);
                    // RCW'lerin sonlandırıcıları çalışsın: Office süreci ancak böyle kapanır
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            bool finished = false;
            while (!(finished = t.Join(200)) && DateTime.UtcNow < end && !ct.IsCancellationRequested) { }

            // Sadece Office'i başlattığımız an ortaya çıkan süreç(ler): 5 sn içinde kapanmazsa sonlandır.
            // Kullanıcının kendi açtığı Word/Excel/PowerPoint'e dokunulmaz.
            List<int> ids;
            lock (mine) ids = mine.ToList();
            KillOurs(ids, finished ? 5000 : 0);

            if (!finished && ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            if (!finished) throw new TimeoutException("Office yanıt vermedi (zaman aşımı)");
            if (err != null)
            {
                var e = err is System.Reflection.TargetInvocationException && err.InnerException != null ? err.InnerException : err;
                if (e is ConvError) throw e;
                var m = e.Message ?? "";
                if (m.Contains("password", StringComparison.OrdinalIgnoreCase) || m.Contains("parola", StringComparison.OrdinalIgnoreCase))
                    throw new ConvError("Dosya parola korumalı");
                throw new ConvError("Office hata verdi: " + m);
            }
        }

        static void KillOurs(List<int> ids, int waitMs)
        {
            if (ids.Count == 0) return;
            var end = DateTime.UtcNow.AddMilliseconds(waitMs);
            while (true)
            {
                var mine = new List<Process>();
                foreach (var id in ids) { try { var p = Process.GetProcessById(id); if (!p.HasExited) mine.Add(p); } catch { } }
                if (mine.Count == 0) return;
                if (DateTime.UtcNow >= end)
                {
                    foreach (var p in mine) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
                    return;
                }
                Thread.Sleep(250);
            }
        }

        static void Release(object o)
        {
            if (o != null && Marshal.IsComObject(o)) { try { Marshal.FinalReleaseComObject(o); } catch { } }
        }

        // ---------- Uygulama yardımcıları ----------

        static void WithWordDoc(dynamic app, string src, bool convert, Action<dynamic> work)
        {
            dynamic docs = null, doc = null;
            bool ours = false;
            try
            {
                app.Visible = false;
                app.DisplayAlerts = 0;            // wdAlertsNone
                app.ScreenUpdating = false;
                docs = app.Documents;
                ours = docs.Count == 0;           // kullanıcının açık belgesi yoksa bu Word bizim
                // Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument)
                doc = docs.Open(src, false, !convert, false, FakePassword);
                work(doc);
            }
            finally
            {
                if (doc != null) { try { doc.Close(0); } catch { } }   // wdDoNotSaveChanges
                Release(doc);
                Release(docs);
                if (ours) { try { app.Quit(0); } catch { } }
            }
        }

        static void PowerPoint(dynamic app, string src, string pdf)
        {
            dynamic pres = null, list = null;
            bool ours = false;
            try
            {
                // PowerPoint'te Visible=false atanamaz; WithWindow=false ile pencere açılmaz
                app.DisplayAlerts = 1;            // ppAlertsNone
                list = app.Presentations;
                ours = list.Count == 0;
                // "dosya::parola::" sözdizimi: parola korumalıysa pencere açmadan hata verir
                // Open(FileName, ReadOnly, Untitled, WithWindow)
                pres = list.Open(src + "::" + FakePassword + "::", -1, 0, 0);
                pres.SaveAs(pdf, 32);             // ppSaveAsPDF
            }
            finally
            {
                if (pres != null) { try { pres.Close(); } catch { } }
                Release(pres);
                Release(list);
                if (ours) { try { app.Quit(); } catch { } }
            }
        }

        static void WithWorkbook(dynamic app, string src, bool csv, Action<dynamic> work)
        {
            dynamic books = null, wb = null;
            bool ours = false;
            try
            {
                app.Visible = false;
                app.DisplayAlerts = false;
                app.ScreenUpdating = false;
                app.AskToUpdateLinks = false;
                books = app.Workbooks;
                ours = books.Count == 0;
                if (csv) wb = books.Open(Filename: src, Local: true); // ayraç bölge ayarına göre
                // Open(Filename, UpdateLinks, ReadOnly, Format, Password)
                else wb = books.Open(src, 0, true, System.Reflection.Missing.Value, FakePassword);
                work(wb);
            }
            finally
            {
                if (wb != null) { try { wb.Close(false); } catch { } }
                Release(wb);
                Release(books);
                if (ours) { try { app.Quit(); } catch { } }
            }
        }

        /// <summary>Tek sayfayı yeni bir kitaba kopyalayıp CSV olarak kaydeder (asıl kitap değişmez).</summary>
        static void SaveSheetCsv(dynamic app, dynamic ws, string path)
        {
            dynamic nb = null;
            try
            {
                ws.Copy();                         // parametresiz Copy: sayfa yeni kitapta açılır
                nb = app.ActiveWorkbook;
                try { nb.SaveAs(Filename: path, FileFormat: 62, Local: true); }   // xlCSVUTF8 (Excel 2016+)
                catch { nb.SaveAs(Filename: path, FileFormat: 6, Local: true); }  // xlCSV (eski Excel)
            }
            finally
            {
                if (nb != null) { try { nb.Close(false); } catch { } }
                Release(nb);
            }
        }

        // ---------- Word'ün "PDF dönüştürülecek" uyarısı ----------
        // Word görünmezken de bu uyarı penceresini bekler. Dönüşüm süresince HKCU'da kapatılır, sonra eski hâline döner.
        // Tessa dönüşüm sırasında çökerse eski değer işaret dosyasında durur; sonraki açılışta RestorePendingPdfWarning geri yükler.

        class PdfWarnUndo { public string Key { get; set; } public bool Had { get; set; } public int Value { get; set; } }
        const string PdfWarnValue = "DisableConvertPdfWarning";
        static string MarkerPath => Path.Combine(Settings.Dir, "pdfwarn.restore.json");

        static PdfWarnUndo SuppressPdfWarning(string ver)
        {
            if (string.IsNullOrEmpty(ver)) ver = "16.0";
            var key = $@"Software\Microsoft\Office\{ver}\Word\Options";
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(key);
                var old = k.GetValue(PdfWarnValue);
                var undo = new PdfWarnUndo { Key = key, Had = old is int, Value = old is int v ? v : 0 };
                if (undo.Had && undo.Value == 1) return null; // zaten kapalı: dokunma
                Directory.CreateDirectory(Settings.Dir);
                File.WriteAllText(MarkerPath, JsonSerializer.Serialize(undo)); // önce işaret, sonra değişiklik
                k.SetValue(PdfWarnValue, 1, RegistryValueKind.DWord);
                return undo;
            }
            catch { return null; }
        }

        static void RestorePdfWarning(PdfWarnUndo undo)
        {
            if (undo == null) return;
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(undo.Key);
                if (undo.Had) k.SetValue(PdfWarnValue, undo.Value, RegistryValueKind.DWord);
                else k.DeleteValue(PdfWarnValue, false);
                File.Delete(MarkerPath);
            }
            catch { }
        }

        /// <summary>Açılışta: önceki oturum PDF -> Word sırasında kapandıysa kayıt defterindeki ayarı eski hâline getirir.</summary>
        public static void RestorePendingPdfWarning()
        {
            try
            {
                if (!File.Exists(MarkerPath)) return;
                var undo = JsonSerializer.Deserialize<PdfWarnUndo>(File.ReadAllText(MarkerPath));
                if (undo?.Key != null && undo.Key.StartsWith(@"Software\Microsoft\Office\", StringComparison.OrdinalIgnoreCase)) RestorePdfWarning(undo);
                else File.Delete(MarkerPath);
            }
            catch { }
        }
    }
}
