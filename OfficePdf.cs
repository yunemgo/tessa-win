using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Tessa
{
    /// <summary>
    /// Word / PowerPoint / Excel dosyalarını Microsoft Office COM otomasyonuyla PDF'e çevirir.
    /// - Office görünmeden çalışır; her dönüşüm kendi STA thread'inde ve sırayla yapılır.
    /// - İş bitince COM nesneleri serbest bırakılır; Tessa'nın başlattığı Office süreci kapanmazsa sonlandırılır (hayalet süreç kalmaz).
    /// - Kullanıcının zaten açık Office belgeleri varsa o Office'e "Quit" denmez, sadece bizim belgemiz kapatılır.
    /// - Parola korumalı dosyada sahte parola verilir: Office görünmez bir parola penceresinde takılmak yerine hata verir.
    /// Hata olursa exception fırlatır; çağıran taraf orijinal dosyayı gönderir.
    /// </summary>
    static class OfficePdf
    {
        enum Kind { None, Word, PowerPoint, Excel }

        static readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);
        const int TimeoutMs = 120_000;
        const string FakePassword = "tessa-yanlis-parola";

        static Kind KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".doc" or ".docx" => Kind.Word,
            ".ppt" or ".pptx" => Kind.PowerPoint,
            ".xls" or ".xlsx" => Kind.Excel,
            _ => Kind.None,
        };

        public static bool IsOffice(string path) => KindOf(path) != Kind.None;

        /// <summary>
        /// [src]'yi PDF'e çevirir; PDF, [outDir] içinde "&lt;ad&gt;.pdf" olarak oluşur ve yolu döner.
        /// [outDir] çağıranın temp klasörüdür, işi bitince o siler.
        /// </summary>
        public static async Task<string> ConvertAsync(string src, string outDir)
        {
            var kind = KindOf(src);
            if (kind == Kind.None) throw new InvalidOperationException("Office dosyası değil");
            var progId = kind switch { Kind.Word => "Word.Application", Kind.PowerPoint => "PowerPoint.Application", _ => "Excel.Application" };
            var type = Type.GetTypeFromProgID(progId) ?? throw new InvalidOperationException("Microsoft Office kurulu değil");
            var pdf = Path.Combine(outDir, Path.GetFileNameWithoutExtension(src) + ".pdf");
            var full = Path.GetFullPath(src);

            await _one.WaitAsync();
            try
            {
                return await Task.Run(() => RunSta(type, kind, full, pdf));
            }
            finally { _one.Release(); }
        }

        static string RunSta(Type type, Kind kind, string src, string pdf)
        {
            var exe = kind switch { Kind.Word => "WINWORD", Kind.PowerPoint => "POWERPNT", _ => "EXCEL" };
            var before = new HashSet<int>(Process.GetProcessesByName(exe).Select(p => p.Id));
            var mine = new List<int>();
            Exception err = null;

            var t = new Thread(() =>
            {
                try { Convert(type, kind, src, pdf, exe, before, mine); }
                catch (Exception ex) { err = ex; }
                finally
                {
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
            bool finished = t.Join(TimeoutMs);

            // Sadece Office'i başlattığımız an ortaya çıkan süreç(ler): 5 sn içinde kapanmazsa sonlandır.
            // Kullanıcının kendi açtığı Word/Excel/PowerPoint'e dokunulmaz.
            List<int> ids;
            lock (mine) ids = mine.ToList();
            KillOurs(ids, finished ? 5000 : 0);

            if (!finished) throw new TimeoutException("PDF dönüşümü zaman aşımına uğradı");
            if (err != null) throw new InvalidOperationException(Clean(err));
            if (!File.Exists(pdf) || new FileInfo(pdf).Length == 0) throw new InvalidOperationException("PDF oluşmadı");
            return pdf;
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

        static string Clean(Exception ex)
        {
            var e = ex is System.Reflection.TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            return e.Message;
        }

        static void Release(object o)
        {
            if (o != null && Marshal.IsComObject(o)) { try { Marshal.FinalReleaseComObject(o); } catch { } }
        }

        static void Convert(Type type, Kind kind, string src, string pdf, string exe, HashSet<int> before, List<int> mine)
        {
            dynamic app = null;
            try
            {
                app = Activator.CreateInstance(type);
                // Office'i başlattığımız an yeni çıkan süreç bizimdir (zaten açık bir Office'e bağlandıysak liste boş kalır)
                lock (mine) mine.AddRange(Process.GetProcessesByName(exe).Select(p => p.Id).Where(id => !before.Contains(id)));
                switch (kind)
                {
                    case Kind.Word: Word(app, src, pdf); break;
                    case Kind.PowerPoint: PowerPoint(app, src, pdf); break;
                    default: Excel(app, src, pdf); break;
                }
            }
            finally
            {
                Release(app);
            }
        }

        static void Word(dynamic app, string src, string pdf)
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
                doc = docs.Open(src, false, true, false, FakePassword);
                doc.ExportAsFixedFormat(pdf, 17); // wdExportFormatPDF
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

        static void Excel(dynamic app, string src, string pdf)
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
                // Open(Filename, UpdateLinks, ReadOnly, Format, Password)
                wb = books.Open(src, 0, true, System.Reflection.Missing.Value, FakePassword);
                wb.ExportAsFixedFormat(0, pdf);   // xlTypePDF
            }
            finally
            {
                if (wb != null) { try { wb.Close(false); } catch { } }
                Release(wb);
                Release(books);
                if (ours) { try { app.Quit(); } catch { } }
            }
        }
    }
}
