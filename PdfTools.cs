using System.IO;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Tessa
{
    /// <summary>
    /// PDF birleştirme, sayfalara bölme, sayfa aralığı ve resimlerden PDF. PDFsharp 6.2.4 (MIT) kullanır;
    /// bu sınıf ilk kez çağrılana kadar PdfSharp yüklenmez (Tessa açılışı yavaşlamaz).
    /// </summary>
    static class PdfTools
    {
        static PdfDocument Open(string path)
        {
            try { return PdfReader.Open(path, PdfDocumentOpenMode.Import); }
            catch (Exception ex)
            {
                var m = ex.Message ?? "";
                if (m.Contains("password", StringComparison.OrdinalIgnoreCase) || m.Contains("encrypt", StringComparison.OrdinalIgnoreCase))
                    throw new ConvError("PDF parola korumalı: " + Path.GetFileName(path));
                throw new ConvError("PDF okunamadı (bozuk ya da desteklenmeyen biçim): " + Path.GetFileName(path));
            }
        }

        public static string Merge(IList<string> inputs, string work, Action<double> progress, CancellationToken ct)
        {
            var dst = Path.Combine(work, Path.GetFileNameWithoutExtension(inputs[0]) + ".pdf");
            using var outDoc = new PdfDocument();
            for (int i = 0; i < inputs.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var src = Open(inputs[i]);
                foreach (var p in src.Pages) outDoc.AddPage(p);
                progress((i + 1) / (double)inputs.Count * 0.9);
            }
            outDoc.Save(dst);
            progress(1);
            return dst;
        }

        public static List<string> Split(string input, string work, Action<double> progress, CancellationToken ct)
        {
            using var src = Open(input);
            int n = src.PageCount;
            if (n == 0) throw new ConvError("PDF'te sayfa yok");
            if (n == 1) throw new ConvError("PDF zaten tek sayfa");
            var stem = Path.GetFileNameWithoutExtension(input);
            int digits = n.ToString().Length;
            var outs = new List<string>();
            for (int i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var one = new PdfDocument();
                one.AddPage(src.Pages[i]);
                var dst = Path.Combine(work, $"{stem}_s{(i + 1).ToString().PadLeft(digits, '0')}.pdf");
                one.Save(dst);
                outs.Add(dst);
                progress((i + 1) / (double)n);
            }
            return outs;
        }

        public static string Range(string input, string spec, string work, CancellationToken ct)
        {
            using var src = Open(input);
            int n = src.PageCount;
            var pages = ParseRange(spec, n);
            using var outDoc = new PdfDocument();
            foreach (var p in pages)
            {
                ct.ThrowIfCancellationRequested();
                outDoc.AddPage(src.Pages[p - 1]);
            }
            var dst = Path.Combine(work, Path.GetFileNameWithoutExtension(input) + ".pdf");
            outDoc.Save(dst);
            return dst;
        }

        /// <summary>"2-5, 7, 9-" -> sayfa numaraları (1'den başlar, sırası korunur). Geçersizse anlaşılır hata.</summary>
        public static List<int> ParseRange(string spec, int count)
        {
            var list = new List<int>();
            spec = (spec ?? "").Replace(" ", "").Replace('–', '-').Replace(';', ',');
            if (spec.Length == 0) throw new ConvError("Sayfa aralığı yaz (ör. 2-5)");
            foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                int a, b;
                var d = part.IndexOf('-');
                if (d < 0) { if (!int.TryParse(part, out a)) throw Bad(count); b = a; }
                else
                {
                    var l = part.Substring(0, d); var r = part.Substring(d + 1);
                    if (!int.TryParse(l.Length == 0 ? "1" : l, out a) || !int.TryParse(r.Length == 0 ? count.ToString() : r, out b)) throw Bad(count);
                }
                if (a < 1 || b < 1 || a > count || b > count) throw new ConvError($"Belge {count} sayfa; aralık 1-{count} içinde olmalı");
                if (a <= b) for (int i = a; i <= b; i++) list.Add(i);
                else for (int i = a; i >= b; i--) list.Add(i);
            }
            if (list.Count == 0) throw Bad(count);
            return list;
        }

        static ConvError Bad(int count) => new ConvError($"Sayfa aralığı anlaşılamadı (ör. 2-5, 7). Belge {count} sayfa");

        /// <summary>Her resim bir A4 sayfası (resmin yönüne göre dikey/yatay, sayfaya sığdırılmış). Resimler JPG olarak gömülür.</summary>
        public static async Task<string> ImagesToPdfAsync(IList<string> inputs, ConvOptions o, string work, Action<double> progress, CancellationToken ct)
        {
            var dst = Path.Combine(work, Path.GetFileNameWithoutExtension(inputs[0]) + ".pdf");
            using var doc = new PdfDocument();
            const double A4W = 595.276, A4H = 841.89;
            for (int i = 0; i < inputs.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                // A4'e 300 dpi'de yetecek kadar (en uzun kenar 3508 px); PDF şişmesin
                var px = await Converter.LoadAsync(inputs[i], o, 3508);
                var ms = new MemoryStream();
                await Converter.SaveAsync(px, "jpg", o.Quality, ms);
                ms.Position = 0;
                bool land = px.W > px.H;
                var page = doc.AddPage();
                page.Width = XUnit.FromPoint(land ? A4H : A4W);
                page.Height = XUnit.FromPoint(land ? A4W : A4H);
                using (var img = XImage.FromStream(ms))
                using (var g = XGraphics.FromPdfPage(page))
                {
                    double pw = page.Width.Point, ph = page.Height.Point;
                    double s = Math.Min(pw / px.W, ph / px.H);
                    double w = px.W * s, h = px.H * s;
                    g.DrawImage(img, (pw - w) / 2, (ph - h) / 2, w, h);
                }
                progress((i + 1) / (double)inputs.Count * 0.95);
            }
            doc.Save(dst);
            progress(1);
            return dst;
        }
    }
}
