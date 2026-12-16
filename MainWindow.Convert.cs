using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessa
{
    /// <summary>
    /// Dönüştür sekmesi. Solda dosyalar: boşken büyük bırakma alanı, sonra liste (her satırda ilerleme ve iptal).
    /// Sağda yalnızca listedeki "hazır" dosyaların hepsine uyan hedefler (çip) ve hedefin seçenekleri.
    /// Dönüşümler sırayla, arka planda (Converter.RunAsync); bir dosyadaki hata diğerlerini durdurmaz.
    /// Dosyalar adanın herhangi bir yerine bırakılabilir (Island_Drop bu sekmedeyken buraya yönlendirir);
    /// raftan sürüklerken "Dönüştür" sekmesinin üstünde durunca sekme değişir.
    /// </summary>
    public partial class MainWindow
    {
        enum CState { Ready, Queued, Running, Done, Failed, Canceled, Unsupported }

        class ConvItem
        {
            public List<string> Inputs;
            public FileKind Kind;
            public CState State;
            public string Target, TargetLabel, Msg, Output;
            public ConvOptions Opt;
            public double Progress;
            public CancellationTokenSource Cts;
            public TextBlock Status;
            public ScaleTransform Bar;
            public FrameworkElement BarBox;
            public string Name => Inputs.Count == 1 ? Path.GetFileName(Inputs[0]) : $"{Inputs.Count} dosya → tek dosya";
        }

        class RecentConv
        {
            public string Path { get; set; }
            public string Label { get; set; }
            public DateTime At { get; set; }
        }

        const int ConvMaxItems = 200;
        const int RecentMax = 10;

        readonly List<ConvItem> _conv = new List<ConvItem>();
        readonly ConvOptions _convOpt = new ConvOptions();
        readonly DispatcherTimer _convNoteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        List<RecentConv> _recent;
        string _convTarget;
        bool _convPumping, _convShown, _convRecentOpen;
        StackPanel _convOptPanel;

        static string RecentPath => Path.Combine(Settings.Dir, "convert.json");

        // ---------- Sekme ----------

        /// <summary>Sekme ilk kez açılınca: HEIF kontrolü (bir kez, arka planda) ve son dönüşümler. Açılışta hiçbir şey yüklenmez.</summary>
        void ConvOnShow()
        {
            if (!_convShown)
            {
                _convShown = true;
                _ = Task.Run(Converter.HasHeifAsync).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(ConvRebuildTargets)));
            }
            ConvRebuildList();
            ConvRebuildTargets();
        }

        void TabConvert_DragEnter(object s, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) TabConvert.IsChecked = true;
        }

        void TabShelf_DragEnter(object s, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && !_draggingOut) TabShelf.IsChecked = true;
        }

        bool ConvPageOn => TabConvert.IsChecked == true && !_wxPageOpen;

        void ConvDropHi(bool on) { if (ConvDrop != null) ConvDrop.Tag = on ? "hi" : null; }

        void ConvSay(string msg)
        {
            ConvNote.Text = msg ?? "";
            _convNoteTimer.Stop();
            _convNoteTimer.Tick -= ConvNoteTick;
            _convNoteTimer.Tick += ConvNoteTick;
            _convNoteTimer.Start();
        }

        void ConvNoteTick(object s, EventArgs e) { _convNoteTimer.Stop(); ConvNote.Text = ""; }

        // ---------- Dosya ekleme ----------

        void ConvPick_Click(object s, RoutedEventArgs e)
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Dönüştürülecek dosyaları seç",
                Multiselect = true,
                Filter = "Desteklenen dosyalar|*.doc;*.docx;*.rtf;*.odt;*.xls;*.xlsx;*.xlsm;*.ods;*.csv;*.ppt;*.pptx;*.odp;*.pdf;" +
                         "*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.gif;*.tif;*.tiff;*.heic;*.heif;" +
                         "*.mp4;*.mov;*.m4v;*.mkv;*.avi;*.wmv;*.3gp;*.webm;*.mp3;*.m4a;*.wav;*.wma;*.aac;*.flac|Tüm dosyalar|*.*",
            };
            _confirming = true; // pencere açıkken ada kapanmasın
            bool ok;
            try { ok = d.ShowDialog(this) == true; }
            finally { _confirming = false; }
            if (ok) ConvAddFiles(d.FileNames);
        }

        /// <summary>Dosya/klasör ekler (klasörün kendi içindeki dosyalar). Dönüştür sekmesini açar.</summary>
        void ConvAddFiles(IEnumerable<string> paths)
        {
            var files = new List<string>();
            foreach (var p in paths)
            {
                if (Directory.Exists(p))
                {
                    try { files.AddRange(Directory.EnumerateFiles(p, "*", new EnumerationOptions { IgnoreInaccessible = true }).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)); }
                    catch { }
                }
                else if (File.Exists(p)) files.Add(p);
            }
            int added = 0, unsupported = 0;
            foreach (var f in files)
            {
                if (_conv.Count >= ConvMaxItems) { ConvSay($"En fazla {ConvMaxItems} dosya"); break; }
                if (_conv.Any(x => x.State == CState.Ready && string.Equals(x.Inputs[0], f, StringComparison.OrdinalIgnoreCase))) continue;
                var k = Converter.KindOf(f);
                _conv.Add(new ConvItem { Inputs = new List<string> { f }, Kind = k, State = k == FileKind.Other ? CState.Unsupported : CState.Ready });
                added++;
                if (k == FileKind.Other) unsupported++;
            }
            if (TabConvert.IsChecked != true) TabConvert.IsChecked = true;
            if (_convRecentOpen) ConvShowRecent(false);
            ConvRebuildList();
            ConvRebuildTargets();
            if (added == 0 && files.Count > 0) ConvSay("Bu dosyalar zaten listede");
            else if (unsupported > 0) ConvSay(unsupported == 1 ? "1 dosyanın türü desteklenmiyor" : unsupported + " dosyanın türü desteklenmiyor");
            else if (added > 0) ConvSay(added == 1 ? "1 dosya eklendi" : added + " dosya eklendi");
        }

        void Shelf_Convert(object s, RoutedEventArgs e)
        {
            var paths = SelectedPaths;
            if (paths.Length == 0) return;
            ConvAddFiles(paths);
        }

        void ConvClear_Click(object s, RoutedEventArgs e)
        {
            _conv.RemoveAll(x => x.State is not (CState.Running or CState.Queued));
            ConvRebuildList();
            ConvRebuildTargets();
        }

        // ---------- Liste ----------

        static string KindLabel(FileKind k) => k switch
        {
            FileKind.Word => "Word belgesi",
            FileKind.Excel => "Excel tablosu",
            FileKind.Csv => "CSV tablosu",
            FileKind.Ppt => "PowerPoint sunusu",
            FileKind.Pdf => "PDF",
            FileKind.Image => "Resim",
            FileKind.Heic => "HEIC resim",
            FileKind.Video => "Video",
            FileKind.Audio => "Ses",
            _ => "Desteklenmeyen tür",
        };

        static string SizeText(string path)
        {
            try
            {
                double b = new FileInfo(path).Length;
                if (b < 1024 * 1024) return Math.Max(1, (int)Math.Round(b / 1024)) + " KB";
                if (b < 1024d * 1024 * 1024) return (b / 1024 / 1024).ToString("0.#") + " MB";
                return (b / 1024 / 1024 / 1024).ToString("0.##") + " GB";
            }
            catch { return ""; }
        }

        string StatusText(ConvItem it) => it.State switch
        {
            CState.Ready => KindLabel(it.Kind) + " · " + SizeText(it.Inputs[0]),
            CState.Unsupported => "Bu dosya türü dönüştürülemiyor",
            CState.Queued => "Sırada · " + it.TargetLabel,
            CState.Running => it.Cts != null && it.Cts.IsCancellationRequested ? "İptal ediliyor..." :
                it.Progress < 0 ? (it.Target is "pdf" or "txt" or "csv" or "xlsx" or "docx" ? "Office ile dönüştürülüyor..." : "Dönüştürülüyor...")
                : $"Dönüştürülüyor · %{(int)Math.Round(it.Progress * 100)}",
            CState.Done => "Bitti · " + Path.GetFileName(it.Output),
            CState.Failed => it.Msg,
            CState.Canceled => "İptal edildi",
            _ => "",
        };

        Button RowBtn(string glyph, string tip, string autoId, RoutedEventHandler click)
        {
            var b = new Button { Content = glyph, ToolTip = tip };
            b.SetResourceReference(StyleProperty, "RowBtn");
            AutomationProperties.SetName(b, tip);
            if (autoId != null) AutomationProperties.SetAutomationId(b, autoId);
            b.Click += click;
            return b;
        }

        void ConvRebuildList()
        {
            if (ConvList == null) return;
            ConvList.Children.Clear();
            bool any = _conv.Count > 0;
            ConvDrop.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            ConvScroll.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            ConvAddBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            ConvClearBtn.Visibility = _conv.Any(x => x.State is not (CState.Running or CState.Queued)) ? Visibility.Visible : Visibility.Collapsed;
            ConvTitle.Text = any ? $"Dosyalar ({_conv.Count})" : "Dosyalar";

            var readyList = _conv.Where(x => x.State == CState.Ready).ToList();
            var sel = Converter.Find(_convTarget ?? "");
            bool showOrder = sel != null && sel.Multi && readyList.Count > 1;
            bool paired = _bridge.IsPaired;

            for (int i = 0; i < _conv.Count; i++)
            {
                var it = _conv[i];
                int idx = i;
                var name = new TextBlock { Text = it.Name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = string.Join("\n", it.Inputs) };
                name.SetResourceReference(TextBlock.FontSizeProperty, "F12");
                name.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                var status = new TextBlock { Text = StatusText(it), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
                status.ToolTip = status.Text;
                status.SetResourceReference(TextBlock.FontSizeProperty, "F10");
                status.SetResourceReference(TextBlock.ForegroundProperty, it.State == CState.Failed ? "Fg" : "SubFg");
                if (it.State == CState.Failed) status.FontWeight = FontWeights.SemiBold;
                it.Status = status;

                var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(name);
                left.Children.Add(status);
                if (it.State is CState.Running or CState.Queued)
                {
                    var track = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 4, 0, 0) };
                    track.SetResourceReference(Border.BackgroundProperty, "BtnHover");
                    var sc = new ScaleTransform(Math.Max(0, it.Progress), 1);
                    var fill = new Border { CornerRadius = new CornerRadius(1.5), RenderTransform = sc, RenderTransformOrigin = new Point(0, 0.5) };
                    fill.SetResourceReference(Border.BackgroundProperty, "Accent");
                    track.Child = fill;
                    it.Bar = sc;
                    it.BarBox = track;
                    track.Visibility = it.State == CState.Running ? Visibility.Visible : Visibility.Hidden;
                    left.Children.Add(track);
                }
                else { it.Bar = null; it.BarBox = null; }

                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                switch (it.State)
                {
                    case CState.Ready:
                        if (showOrder)
                        {
                            btns.Children.Add(RowBtn("", "Yukarı taşı", "ConvUp" + i, (s, e) => ConvMove(idx, -1)));
                            btns.Children.Add(RowBtn("", "Aşağı taşı", "ConvDown" + i, (s, e) => ConvMove(idx, 1)));
                        }
                        btns.Children.Add(RowBtn("", "Listeden kaldır", "ConvDel" + i, (s, e) => ConvRemove(it)));
                        break;
                    case CState.Queued:
                        btns.Children.Add(RowBtn("", "Sıradan çıkar", "ConvDel" + i, (s, e) => ConvRemove(it)));
                        break;
                    case CState.Running:
                        btns.Children.Add(RowBtn("", "İptal", "ConvCancel" + i, (s, e) => { it.Cts?.Cancel(); ConvUpdateRow(it); }));
                        break;
                    case CState.Done:
                        btns.Children.Add(RowBtn("", "Klasörde göster", "ConvShow" + i, (s, e) => ShowInFolder(it.Output)));
                        btns.Children.Add(RowBtn("", "Rafa ekle", "ConvShelf" + i, (s, e) => ConvToShelf(it.Output)));
                        if (paired) btns.Children.Add(RowBtn("", "Cihaza gönder", "ConvSend" + i, async (s, e) => await ConvSendAsync(it.Output)));
                        btns.Children.Add(RowBtn("", "Listeden kaldır", "ConvDel" + i, (s, e) => ConvRemove(it)));
                        break;
                    default:
                        btns.Children.Add(RowBtn("", "Listeden kaldır", "ConvDel" + i, (s, e) => ConvRemove(it)));
                        break;
                }

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(left);
                Grid.SetColumn(btns, 1);
                g.Children.Add(btns);

                var row = new Border { Child = g, Padding = new Thickness(10, 5, 6, 5), Margin = new Thickness(0, 0, 0, 4) };
                row.SetResourceReference(Border.BackgroundProperty, "BtnBg");
                row.SetResourceReference(Border.CornerRadiusProperty, "RBox");
                AutomationProperties.SetAutomationId(row, "ConvRow" + i);
                AutomationProperties.SetName(row, it.Name);
                if (it.State == CState.Done)
                {
                    // Bitmiş satıra tıklayınca çıktı açılır
                    left.Cursor = Cursors.Hand;
                    left.Background = Brushes.Transparent;
                    left.ToolTip = "Açmak için tıkla: " + it.Output;
                    left.MouseLeftButtonUp += (s, e) => OpenOrSay(it.Output);
                }
                ConvList.Children.Add(row);
            }
        }

        /// <summary>Satırın durum yazısını ve ilerleme çubuğunu günceller (yeniden çizmeden).</summary>
        void ConvUpdateRow(ConvItem it)
        {
            if (it.Status == null) return;
            it.Status.Text = StatusText(it);
            it.Status.ToolTip = it.Status.Text;
            if (it.Bar != null) it.Bar.ScaleX = it.Progress < 0 ? 1 : Math.Clamp(it.Progress, 0, 1);
            if (it.BarBox != null)
            {
                it.BarBox.Visibility = it.State == CState.Running ? Visibility.Visible : Visibility.Hidden;
                it.BarBox.Opacity = it.Progress < 0 ? 0.35 : 1; // belirsiz ilerleme (Office): soluk dolu çubuk
            }
        }

        void ConvMove(int i, int dir)
        {
            int j = i + dir;
            // sadece hazır dosyalar arasında yer değiştir
            while (j >= 0 && j < _conv.Count && _conv[j].State != CState.Ready) j += dir;
            if (j < 0 || j >= _conv.Count) return;
            (_conv[i], _conv[j]) = (_conv[j], _conv[i]);
            ConvRebuildList();
        }

        void ConvRemove(ConvItem it)
        {
            if (it.State == CState.Running) { it.Cts?.Cancel(); return; }
            _conv.Remove(it);
            ConvRebuildList();
            ConvRebuildTargets();
        }

        // ---------- Hedefler ve seçenekler ----------

        List<ConvItem> ReadyItems => _conv.Where(x => x.State == CState.Ready).ToList();

        void ConvRebuildTargets()
        {
            if (ConvOpts == null) return;
            ConvOpts.Children.Clear();
            _convOptPanel = null;
            var ready = ReadyItems;
            if (ready.Count == 0)
            {
                ConvRightTitle.Text = "Neye dönüştürülsün?";
                var hint = _conv.Count == 0 ? "Soldaki alana dosya bırak ya da seç. Türüne göre yapılabilecek dönüşümler burada çıkar."
                    : "Dönüştürülecek yeni dosya yok. \"Ekle\" ile dosya ekle.";
                ConvOpts.Children.Add(SubText(hint, 0));
                _convTarget = null;
                ConvUpdateGo();
                return;
            }
            var kinds = ready.Select(x => x.Kind).Distinct().ToList();
            ConvRightTitle.Text = kinds.Count == 1
                ? $"Neye dönüştürülsün? ({(ready.Count == 1 ? KindLabel(kinds[0]) : ready.Count + " " + KindLabel(kinds[0]))})"
                : $"Neye dönüştürülsün? ({ready.Count} dosya)";
            var targets = Converter.Targets.Where(t => kinds.All(t.Accepts) && (!t.Multi || ready.Count >= t.MinFiles)).ToList();
            if (targets.Count == 0)
            {
                ConvOpts.Children.Add(SubText("Bu dosyaların hepsine uyan bir dönüşüm yok. Farklı türleri ayrı ayrı dönüştür.", 0));
                _convTarget = null;
                ConvUpdateGo();
                return;
            }
            var wrap = new WrapPanel();
            bool keep = false;
            foreach (var t in targets)
            {
                var reason = kinds.Select(k => Converter.Missing(t, k)).FirstOrDefault(r => r != null);
                object content = t.Label;
                if (reason != null)
                {
                    var sp = new StackPanel();
                    sp.Children.Add(new TextBlock { Text = t.Label, HorizontalAlignment = HorizontalAlignment.Center });
                    var r = new TextBlock { Text = reason, HorizontalAlignment = HorizontalAlignment.Center };
                    r.SetResourceReference(TextBlock.FontSizeProperty, "F9");
                    sp.Children.Add(r);
                    content = sp;
                }
                var chip = new RadioButton { Content = content, GroupName = "convt", IsEnabled = reason == null, Tag = t.Id };
                chip.SetResourceReference(StyleProperty, "Chip");
                AutomationProperties.SetAutomationId(chip, "ConvT_" + t.Id);
                AutomationProperties.SetName(chip, t.Label);
                if (reason != null) { chip.ToolTip = reason; ToolTipService.SetShowOnDisabled(chip, true); }
                if (reason == null && t.Id == _convTarget) { chip.IsChecked = true; keep = true; }
                chip.Checked += (s, e) => { _convTarget = t.Id; ConvRebuildOptions(); ConvRebuildList(); ConvUpdateGo(); };
                wrap.Children.Add(chip);
            }
            if (!keep) _convTarget = null;
            ConvOpts.Children.Add(wrap);
            _convOptPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            ConvOpts.Children.Add(_convOptPanel);
            ConvRebuildOptions();
            ConvUpdateGo();
        }

        TextBlock SubText(string text, double top = 8)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 4) };
            t.SetResourceReference(TextBlock.FontSizeProperty, "F11");
            t.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            return t;
        }

        WrapPanel ChoiceRow(string group, (string val, string label)[] opts, string current, Action<string> set)
        {
            var w = new WrapPanel();
            foreach (var (val, label) in opts)
            {
                var rb = new RadioButton { Content = label, GroupName = group, IsChecked = val == current };
                rb.SetResourceReference(StyleProperty, "Chip");
                AutomationProperties.SetAutomationId(rb, "ConvO_" + group + "_" + val);
                rb.Checked += (s, e) => set(val);
                w.Children.Add(rb);
            }
            return w;
        }

        TextBox OptBox(string text, double width, string autoId, Action<string> changed)
        {
            var tb = new TextBox { Text = text, Width = width, TextAlignment = TextAlignment.Left };
            tb.SetResourceReference(StyleProperty, "Box");
            tb.SetResourceReference(TextBox.FontSizeProperty, "F11");
            AutomationProperties.SetAutomationId(tb, autoId);
            tb.TextChanged += (s, e) => changed(tb.Text);
            return tb;
        }

        void ConvRebuildOptions()
        {
            var p = _convOptPanel;
            if (p == null) return;
            p.Children.Clear();
            var o = _convOpt;
            var ready = ReadyItems;
            switch (_convTarget)
            {
                case "pdfimg":
                    p.Children.Add(SubText("Biçim", 4));
                    p.Children.Add(ChoiceRow("fmt", new[] { ("png", "PNG"), ("jpg", "JPG") }, o.ImgFmt, v => o.ImgFmt = v));
                    p.Children.Add(SubText("Çözünürlük"));
                    p.Children.Add(ChoiceRow("dpi", new[] { ("96", "96 dpi (ekran)"), ("150", "150 dpi"), ("300", "300 dpi (baskı)") }, o.Dpi.ToString(),
                        v => o.Dpi = int.Parse(v)));
                    p.Children.Add(SubText("Her sayfa ayrı bir resim olur."));
                    break;
                case "jpg": case "png": case "bmp": case "resize":
                    ResizeOptions(p, o);
                    if (_convTarget == "jpg" || (_convTarget == "resize" && ready.Any(x => !(Path.GetExtension(x.Inputs[0]).ToLowerInvariant() is ".png" or ".bmp" or ".gif" or ".tif" or ".tiff"))))
                        QualityOption(p, o);
                    if (_convTarget == "resize")
                        p.Children.Add(SubText("Aynı biçimde kaydedilir (WEBP ve HEIC JPG olur)."));
                    break;
                case "imgpdf":
                    QualityOption(p, o);
                    p.Children.Add(SubText(ready.Count > 1 ? "Her resim bir A4 sayfası olur. Sırayı soldaki ↑ ↓ ile değiştir." : "Resim A4 sayfasına sığdırılır."));
                    break;
                case "merge":
                    p.Children.Add(SubText("PDF'ler listedeki sırayla birleşir. Sırayı soldaki ↑ ↓ ile değiştir.", 4));
                    break;
                case "split":
                    p.Children.Add(SubText("Her sayfa ayrı bir PDF olur; hepsi bir klasöre kaydedilir.", 4));
                    break;
                case "range":
                    p.Children.Add(SubText("Sayfalar (ör. 2-5, 7)", 4));
                    p.Children.Add(OptBox(o.Pages, 140, "ConvPages", v => { o.Pages = v; ConvUpdateGo(); }));
                    break;
                case "csv":
                    // xlsx'te sayfa sayısı Excel'i açmadan okunur; .xls'te bilinmez (seçenek yine gösterilir)
                    if (ready.Any(x => Converter.SheetCount(x.Inputs[0]) != 1))
                    {
                        var cb = new CheckBox { IsChecked = o.CsvAll, Margin = new Thickness(0, 6, 0, 0), Content = new TextBlock { Text = "Tüm sayfalar (ayrı CSV'ler)", TextWrapping = TextWrapping.Wrap } };
                        cb.SetResourceReference(StyleProperty, "Toggle");
                        AutomationProperties.SetAutomationId(cb, "ConvCsvAll");
                        cb.Click += (s, e) => o.CsvAll = cb.IsChecked == true;
                        p.Children.Add(cb);
                        p.Children.Add(SubText("Kapalıyken sadece etkin sayfa çevrilir."));
                    }
                    else p.Children.Add(SubText("Tablo CSV olarak kaydedilir.", 4));
                    break;
                case "docx":
                    p.Children.Add(SubText("Word PDF'i düzenlenebilir belgeye çevirir. Taranmış (resim olan) PDF'lerde sonuç iyi olmayabilir.", 4));
                    break;
                case "txt":
                    p.Children.Add(SubText("Sadece metin kalır (UTF-8).", 4));
                    break;
                case "v720": case "v480":
                    p.Children.Add(SubText("Görüntü oranı korunur, dosya MP4 olur. Video zaten küçükse dönüştürülmez.", 4));
                    break;
                case "mp3": case "m4a": case "wav":
                    if (ready.Any(x => x.Kind == FileKind.Video)) p.Children.Add(SubText("Videonun sesi ayrı dosya olarak kaydedilir.", 4));
                    break;
            }
            // Çıktının yeri
            p.Children.Add(SubText(_settings.ConvertToFolder ? "Kayıt yeri: Belgeler\\Tessa\\Dönüştürülenler" : "Kayıt yeri: orijinalin yanı (ad_donusturuldu)"));
        }

        void ResizeOptions(StackPanel p, ConvOptions o)
        {
            p.Children.Add(SubText("Boyut", 4));
            var box = OptBox(o.ResizeVal.ToString(), 70, "ConvResizeVal", v => { o.ResizeVal = int.TryParse(v, out var n) ? n : 0; ConvUpdateGo(); });
            var unit = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            unit.SetResourceReference(TextBlock.FontSizeProperty, "F11");
            unit.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            line.Children.Add(box);
            line.Children.Add(unit);
            void Sync()
            {
                line.Visibility = o.Resize == "none" ? Visibility.Collapsed : Visibility.Visible;
                unit.Text = o.Resize == "pct" ? "% (100 = aynı)" : "px, en uzun kenar";
            }
            p.Children.Add(ChoiceRow("size", new[] { ("none", "Aynı"), ("pct", "Yüzde"), ("px", "En uzun kenar") }, o.Resize, v =>
            {
                o.Resize = v;
                if (v == "pct" && (o.ResizeVal <= 0 || o.ResizeVal > 400)) box.Text = "50";
                if (v == "px" && o.ResizeVal < 16) box.Text = "1920";
                Sync();
                ConvUpdateGo();
            }));
            p.Children.Add(line);
            Sync();
        }

        void QualityOption(StackPanel p, ConvOptions o)
        {
            var label = SubText("JPG kalitesi: " + o.Quality);
            p.Children.Add(label);
            var sl = new Slider { Minimum = 10, Maximum = 100, Value = o.Quality, IsSnapToTickEnabled = true, TickFrequency = 5, Margin = new Thickness(0, 0, 8, 0) };
            sl.SetResourceReference(StyleProperty, "VolSlider");
            AutomationProperties.SetAutomationId(sl, "ConvQuality");
            sl.ValueChanged += (s, e) => { o.Quality = (int)sl.Value; label.Text = "JPG kalitesi: " + o.Quality; };
            p.Children.Add(sl);
        }

        /// <summary>Dönüştür düğmesi ve yanındaki özet ("3 dosya → PDF").</summary>
        void ConvUpdateGo()
        {
            var t = Converter.Find(_convTarget ?? "");
            var ready = ReadyItems;
            string why = null;
            if (t == null) why = ready.Count == 0 ? "" : "Bir hedef seç";
            else if (t.Id == "range" && string.IsNullOrWhiteSpace(_convOpt.Pages)) why = "Sayfa aralığını yaz";
            else if (t.Id is "jpg" or "png" or "bmp" or "resize" && _convOpt.Resize != "none" && _convOpt.ResizeVal <= 0) why = "Boyutu yaz";
            ConvGo.IsEnabled = why == null;
            ConvGo.Opacity = why == null ? 1 : 0.5;
            ConvGoHint.Text = why ?? (t.Multi ? $"{ready.Count} dosya → tek {(t.Id == "merge" || t.Id == "imgpdf" ? "PDF" : t.Label)}"
                                              : (ready.Count == 1 ? "1 dosya" : ready.Count + " dosya") + " → " + t.Label);
        }

        // ---------- Çalıştırma ----------

        void ConvGo_Click(object s, RoutedEventArgs e)
        {
            var t = Converter.Find(_convTarget ?? "");
            var ready = ReadyItems.Where(x => t != null && t.Accepts(x.Kind)).ToList();
            if (t == null || ready.Count == 0) return;
            var o = _convOpt;
            var opt = new ConvOptions { ImgFmt = o.ImgFmt, Dpi = o.Dpi, Quality = o.Quality, Resize = o.Resize, ResizeVal = o.ResizeVal, Pages = o.Pages, CsvAll = o.CsvAll };
            var label = t.Id is "v720" or "v480" ? t.Label : "→ " + t.Label;
            if (t.Multi)
            {
                var combined = new ConvItem
                {
                    Inputs = ready.SelectMany(x => x.Inputs).ToList(), Kind = ready[0].Kind, State = CState.Queued,
                    Target = t.Id, TargetLabel = t.Id == "merge" ? "PDF'ler birleştiriliyor" : "Resimler → tek PDF", Opt = opt,
                };
                int at = _conv.IndexOf(ready[0]);
                foreach (var r in ready) _conv.Remove(r);
                _conv.Insert(Math.Min(at, _conv.Count), combined);
            }
            else
            {
                foreach (var r in ready) { r.State = CState.Queued; r.Target = t.Id; r.TargetLabel = label; r.Opt = opt; }
            }
            ConvRebuildList();
            ConvRebuildTargets();
            ConvPump();
        }

        async void ConvPump()
        {
            if (_convPumping) return;
            _convPumping = true;
            int ok = 0, fail = 0;
            try
            {
                while (true)
                {
                    var it = _conv.FirstOrDefault(x => x.State == CState.Queued);
                    if (it == null) break;
                    await ConvRunOne(it);
                    if (it.State == CState.Done) ok++;
                    else if (it.State == CState.Failed) fail++;
                }
            }
            finally { _convPumping = false; }
            if (ok + fail == 0) return;
            var msg = fail == 0 ? (ok == 1 ? "Dönüştürüldü" : ok + " dosya dönüştürüldü")
                : ok == 0 ? "Dönüştürülemedi" : $"{ok} dönüştürüldü, {fail} hata";
            if (_expanded && ConvPageOn) ConvSay(msg);
            else Announce(msg);
            if (DevMode.Shot && Environment.GetEnvironmentVariable("TESSA_DEV_CONV_EXIT") == "1")
            {
                DevMode.Log("conv done ok=" + ok + " fail=" + fail);
                Application.Current.Shutdown(); // test: kapanışın takılmadığını ölçmek için
            }
        }

        async Task ConvRunOne(ConvItem it)
        {
            it.State = CState.Running;
            it.Progress = 0;
            it.Cts = new CancellationTokenSource();
            ConvRebuildList();
            var work = Converter.NewWork();
            var ct = it.Cts.Token;
            DevMode.Log("conv start " + it.Target + " " + it.Name);
            try
            {
                var inputs = it.Inputs.ToList();
                var outs = await Task.Run(() => Converter.RunAsync(it.Target, inputs, it.Opt, work,
                    p => Dispatcher.BeginInvoke(new Action(() => { if (it.State == CState.Running) { it.Progress = p; ConvUpdateRow(it); } })), ct));
                ct.ThrowIfCancellationRequested();
                bool toFolder = _settings.ConvertToFolder;
                it.Output = await Task.Run(() => Converter.Place(outs, inputs[0], toFolder));
                it.State = CState.Done;
                AddRecent(it.Output, Converter.Find(it.Target)?.Label ?? "");
                DevMode.Log("conv ok " + it.Output);
            }
            catch (Exception ex)
            {
                it.State = ex is OperationCanceledException ? CState.Canceled : CState.Failed;
                it.Msg = Converter.Friendly(ex);
                DevMode.Log("conv fail " + it.Msg);
            }
            finally
            {
                it.Cts.Dispose();
                it.Cts = null;
                var w = work;
                _ = Task.Run(() => Converter.DeleteDir(w));
            }
            ConvRebuildList();
        }

        // ---------- Bitenler ----------

        static void ShowInFolder(string path)
        {
            try
            {
                if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
                else if (Directory.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        }

        void OpenOrSay(string path)
        {
            if (Exists(path)) OpenPath(path);
            else ConvSay("Dosya bulunamadı (taşınmış ya da silinmiş)");
        }

        void ConvToShelf(string path)
        {
            if (!Exists(path)) { ConvSay("Dosya bulunamadı"); return; }
            AddToShelf(path);
            ConvSay("Rafa eklendi");
        }

        async Task ConvSendAsync(string path)
        {
            if (!Exists(path)) { ConvSay("Dosya bulunamadı"); return; }
            var snap = _bridge.Snapshot();
            if (snap.Count == 0) { ConvSay("Önce bir cihaz eşleştir (Ayarlar)"); return; }
            string[] tk;
            if (snap.Count == 1) tk = new[] { snap[0].Token };
            else
            {
                int k = await AskChoiceAsync("Hangi cihaza gönderilsin?", snap.Select(d => d.Name).ToList());
                if (k < 0) return;
                tk = new[] { snap[k].Token };
            }
            ConvSay("Cihaza gönderiliyor");
            await SendToDevices(new[] { path }, tk);
        }

        // ---------- Son dönüşümler ----------

        void LoadRecent()
        {
            if (_recent != null) return;
            try { _recent = File.Exists(RecentPath) ? JsonSerializer.Deserialize<List<RecentConv>>(File.ReadAllText(RecentPath)) : null; }
            catch { }
            _recent ??= new List<RecentConv>();
        }

        void AddRecent(string path, string label)
        {
            LoadRecent();
            _recent.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
            _recent.Insert(0, new RecentConv { Path = path, Label = label, At = DateTime.Now });
            if (_recent.Count > RecentMax) _recent.RemoveRange(RecentMax, _recent.Count - RecentMax);
            try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(RecentPath, JsonSerializer.Serialize(_recent)); } catch { }
            if (_convRecentOpen) ConvRebuildRecent();
        }

        void ConvRecent_Click(object s, RoutedEventArgs e) => ConvShowRecent(!_convRecentOpen);

        void ConvShowRecent(bool on)
        {
            _convRecentOpen = on;
            ConvRecentScroll.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            ConvOptsScroll.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            ConvGoRow.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            ConvRecentBtn.Content = on ? "Geri" : "Son dönüşümler";
            ConvRightTitle.Text = on ? "Son dönüşümler" : ConvRightTitle.Text;
            if (on) ConvRebuildRecent();
            else ConvRebuildTargets();
        }

        void ConvRebuildRecent()
        {
            LoadRecent();
            ConvRecentList.Children.Clear();
            if (_recent.Count == 0) { ConvRecentList.Children.Add(SubText("Henüz dönüşüm yok.", 0)); return; }
            for (int i = 0; i < _recent.Count; i++)
            {
                var r = _recent[i];
                bool there = Exists(r.Path);
                var name = new TextBlock { Text = Path.GetFileName(r.Path.TrimEnd('\\')), TextTrimming = TextTrimming.CharacterEllipsis };
                name.SetResourceReference(TextBlock.FontSizeProperty, "F12");
                name.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                var sub = new TextBlock { Text = (string.IsNullOrEmpty(r.Label) ? "" : r.Label + " · ") + r.At.ToString("d MMM HH:mm") + (there ? "" : " · bulunamadı"),
                                          TextTrimming = TextTrimming.CharacterEllipsis };
                sub.SetResourceReference(TextBlock.FontSizeProperty, "F10");
                sub.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                var sp = new StackPanel { Margin = new Thickness(8, 2, 4, 2) };
                sp.Children.Add(name);
                sp.Children.Add(sub);
                var b = new Button { Content = sp, ToolTip = r.Path, HorizontalContentAlignment = HorizontalAlignment.Stretch, Opacity = there ? 1 : 0.6 };
                b.SetResourceReference(StyleProperty, "FlatRow");
                AutomationProperties.SetAutomationId(b, "ConvRecent" + i);
                AutomationProperties.SetName(b, name.Text);
                var path = r.Path;
                b.Click += (s, e) => OpenOrSay(path);

                var g = new Grid { Margin = new Thickness(0, 0, 0, 2) };
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(b);
                if (there)
                {
                    var f = RowBtn("", "Klasörde göster", "ConvRecentDir" + i, (s, e) => ShowInFolder(path));
                    f.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(f, 1);
                    g.Children.Add(f);
                }
                ConvRecentList.Children.Add(g);
            }
        }

        // ---------- Test ----------

        /// <summary>
        /// Test modu (TESSA_DEV_PAGE=convert): TESSA_DEV_CONV="a|b" listeye ekler; TESSA_DEV_CONV_JOBS="pdf:a.docx;merge:x.pdf,y.pdf"
        /// işleri sıraya koyup çalıştırır; TESSA_DEV_CONV_EXIT=1 bitince Tessa'yı kapatır (kapanış takılıyor mu ölçmek için).
        /// </summary>
        void DevConvert()
        {
            var add = Environment.GetEnvironmentVariable("TESSA_DEV_CONV");
            if (!string.IsNullOrEmpty(add)) ConvAddFiles(add.Split('|', StringSplitOptions.RemoveEmptyEntries));
            var jobs = Environment.GetEnvironmentVariable("TESSA_DEV_CONV_JOBS");
            if (string.IsNullOrEmpty(jobs)) return;
            foreach (var job in jobs.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var i = job.IndexOf(':', 2); // "C:\..." yollarındaki iki noktayı atla: hedef adı en az 2 harf
                var t = Converter.Find(job.Substring(0, i));
                var files = job.Substring(i + 1).Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
                if (t == null || files.Count == 0) continue;
                var opt = new ConvOptions { Pages = "1", Resize = "pct", ResizeVal = 50 };
                if (t.Multi) _conv.Add(new ConvItem { Inputs = files, Kind = Converter.KindOf(files[0]), State = CState.Queued, Target = t.Id, TargetLabel = t.Label, Opt = opt });
                else foreach (var f in files)
                    _conv.Add(new ConvItem { Inputs = new List<string> { f }, Kind = Converter.KindOf(f), State = CState.Queued, Target = t.Id, TargetLabel = "→ " + t.Label, Opt = opt });
            }
            ConvRebuildList();
            ConvPump();
        }

        // ---------- Ayar ----------

        void ConvFolder_Click(object s, RoutedEventArgs e)
        {
            _settings.ConvertToFolder = ConvFolderCheck.IsChecked == true;
            _settings.Save();
        }
    }
}
