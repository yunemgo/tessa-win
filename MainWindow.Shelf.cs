using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Tessa
{
    /// <summary>
    /// Raf sekmesi: Windows masaüstü gibi seçim (dikdörtgen, Ctrl/Shift+tık, Ctrl+A), cihaz kartına ve
    /// Tessa dışına (Explorer, WhatsApp, Chrome...) sürükleme, klasörün içine girme, Delete/Enter/Ctrl+C.
    /// Rafın kendisi `_shelf` (kalıcı); klasör görünümü `_folderItems` (geçici, rafa yazılmaz).
    /// </summary>
    public partial class MainWindow
    {
        const string ShelfRootHint = "Dosya veya klasörü adaya sürükle\nÇift tıkla: aç · Sağ tık: seçenekler";
        const int FolderMax = 2000;   // klasör görünümünde en fazla bu kadar öğe (simgeler RAM yer)
        const int ZipAskOver = 50;    // klasörde bundan fazla dosya varsa "tek tek / zip" sorulur
        const int OpenMax = 15;       // Enter ile en fazla bu kadar dosya açılır

        readonly ObservableCollection<ShelfItem> _folderItems = new ObservableCollection<ShelfItem>();
        readonly Stack<string> _folderStack = new Stack<string>();
        string _folderPath;          // null = rafın kendisi
        int _folderLoad;             // eski yüklemenin sonucu yenisini ezmesin
        bool _folderLoading;
        bool InFolder => _folderPath != null;

        // seçim dikdörtgeni (koordinatlar kaydırılmış içeriğe göre: kaydırınca dikdörtgen kaymaz)
        bool _banding;
        Point _bandStart;
        HashSet<object> _bandBase;
        ScrollViewer _shelfSv;

        static string NameOf(string path)
        {
            var n = Path.GetFileName(path.TrimEnd('\\'));
            return string.IsNullOrEmpty(n) ? path : n;
        }

        static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

        // ---------- Raf (kalıcı liste) ----------
        void AddToShelf(string path, bool save = true)
        {
            if (!Exists(path)) return;
            if (_shelf.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) return;
            _shelf.Add(new ShelfItem(path));
            if (save) SaveShelf();
            UpdateShelfHint();
        }

        void SaveShelf()
        {
            _settings.Shelf = _shelf.Select(x => x.Path).ToList();
            _settings.Save();
            UpdateShelfHint();
        }

        void UpdateShelfHint()
        {
            if (InFolder)
            {
                ShelfHint.Text = _folderLoading ? "Yükleniyor..." : "Klasör boş";
                ShelfHint.Visibility = _folderItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                ShelfHint.Text = ShelfRootHint;
                ShelfHint.Visibility = _shelf.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        ShelfItem Selected => ShelfList.SelectedItem as ShelfItem;
        List<ShelfItem> SelectedItems => ShelfList.SelectedItems.Cast<ShelfItem>().ToList();
        string[] SelectedPaths => SelectedItems.Select(x => x.Path).Where(Exists).ToArray();

        static void OpenPath(string p)
        {
            try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("Açılamadı: " + ex.Message, "Tessa"); }
        }

        /// <summary>Tek klasör: rafın içinde açılır. Diğerleri varsayılan programla (klasörler Explorer'da).</summary>
        void OpenItems(List<ShelfItem> items)
        {
            if (items.Count == 0) return;
            if (items.Count == 1 && items[0].IsDir && Directory.Exists(items[0].Path)) { ShelfEnter(items[0].Path); return; }
            foreach (var it in items.Take(OpenMax)) OpenPath(it.Path);
            if (items.Count > OpenMax) TabletStatus.Text = $"İlk {OpenMax} öğe açıldı";
        }

        // ---------- Klasörün içi ----------
        async void ShelfEnter(string dir, bool push = true)
        {
            if (push && _folderPath != null) _folderStack.Push(_folderPath);
            _folderPath = dir;
            ShelfList.ItemsSource = _folderItems;
            _folderItems.Clear();
            ShelfBack.Visibility = Visibility.Visible;
            ShelfTitle.Text = "Raf › " + NameOf(dir);
            ShelfTitle.ToolTip = dir;
            int my = ++_folderLoad;
            _folderLoading = true;
            UpdateShelfHint();
            List<ShelfItem> items;
            try { items = await Task.Run(() => ListFolder(dir)); }
            catch (Exception ex) { items = new List<ShelfItem>(); TabletStatus.Text = "Klasör açılamadı: " + ex.Message; }
            if (my != _folderLoad) return; // bu arada başka yere gidildi
            _folderLoading = false;
            foreach (var it in items) _folderItems.Add(it);
            UpdateShelfHint();
            ShelfList.Focus();
        }

        static List<ShelfItem> ListFolder(string dir)
        {
            var opt = new EnumerationOptions { IgnoreInaccessible = true }; // gizli ve sistem dosyaları varsayılan olarak atlanır
            var cmp = StringComparer.CurrentCultureIgnoreCase;
            var dirs = Directory.EnumerateDirectories(dir, "*", opt).OrderBy(x => x, cmp);
            var files = Directory.EnumerateFiles(dir, "*", opt).OrderBy(x => x, cmp);
            return dirs.Concat(files).Take(FolderMax).Select(p => new ShelfItem(p)).ToList();
        }

        void ShelfBack_Click(object s, RoutedEventArgs e) => ShelfGoBack();

        void ShelfGoBack()
        {
            if (!InFolder) return;
            if (_folderStack.Count > 0) ShelfEnter(_folderStack.Pop(), push: false);
            else ShelfGoRoot();
        }

        void ShelfGoRoot()
        {
            if (!InFolder) return;
            _folderLoad++;
            _folderLoading = false;
            _folderStack.Clear();
            _folderPath = null;
            ShelfList.ItemsSource = _shelf;
            _folderItems.Clear();
            ShelfBack.Visibility = Visibility.Collapsed;
            ShelfTitle.Text = "Raf";
            ShelfTitle.ToolTip = null;
            UpdateShelfHint();
        }

        // ---------- Kısayollar (Window_PreviewKeyDown, Raf sekmesi açıkken) ----------
        void ShelfKey(KeyEventArgs e, bool ctrl)
        {
            bool none = Keyboard.Modifiers == ModifierKeys.None;
            if (e.Key == Key.Delete && none)
            {
                e.Handled = true;
                if (InFolder) TabletStatus.Text = "Klasörün içindekiler rafta değil, kaldırılamaz";
                else RemoveSelected();
            }
            else if (e.Key == Key.Z && ctrl) { e.Handled = true; ShelfGoRoot(); UndoRemove(); }
            else if (e.Key == Key.A && ctrl) { e.Handled = true; ShelfList.SelectAll(); }
            else if (e.Key == Key.C && ctrl) { e.Handled = true; CopySelected(); }
            else if (e.Key == Key.Enter && none) { e.Handled = true; OpenItems(SelectedItems); }
            else if (e.Key == Key.Back && none && InFolder) { e.Handled = true; ShelfGoBack(); }
        }

        /// <summary>Normal Windows dosya verisi: dosya yolları + "kopyala" (taşıma değil) işareti.</summary>
        static DataObject MakeFileData(string[] paths)
        {
            var data = new DataObject();
            var sc = new StringCollection();
            sc.AddRange(paths);
            data.SetFileDropList(sc);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1))); // DROPEFFECT_COPY
            return data;
        }

        void CopySelected()
        {
            var paths = SelectedPaths;
            if (paths.Length == 0) return;
            try
            {
                Clipboard.SetDataObject(MakeFileData(paths), true);
                TabletStatus.Text = paths.Length == 1 ? "Panoya kopyalandı: " + NameOf(paths[0]) : $"{paths.Length} öğe panoya kopyalandı";
            }
            catch (Exception ex) { TabletStatus.Text = "Panoya kopyalanamadı: " + ex.Message; }
        }

        // ---------- Sağ tık menüsü ----------
        void ShelfMenu_Opened(object sender, RoutedEventArgs e)
        {
            var sel = SelectedItems;
            MenuExplorer.Visibility = sel.Count == 1 && sel[0].IsDir ? Visibility.Visible : Visibility.Collapsed;
            MenuAddShelf.Visibility = InFolder ? Visibility.Visible : Visibility.Collapsed;
            var rootOnly = InFolder ? Visibility.Collapsed : Visibility.Visible;
            MenuSep.Visibility = rootOnly;
            MenuRemove.Visibility = rootOnly;
            MenuClear.Visibility = rootOnly;

            SendMenu.Items.Clear();
            var devs = _bridge.Snapshot();
            if (devs.Count == 0)
            {
                SendMenu.Items.Add(new MenuItem { Header = "Eşleşmiş cihaz yok", IsEnabled = false });
                return;
            }
            foreach (var d in devs)
            {
                var mi = new MenuItem { Header = d.Name + (d.Online ? "" : " (çevrimdışı)"), Tag = d.Token };
                mi.Click += ShelfSendTo;
                SendMenu.Items.Add(mi);
            }
            if (devs.Count > 1)
            {
                var all = new MenuItem { Header = "Tümüne", Tag = "*" };
                all.Click += ShelfSendTo;
                SendMenu.Items.Add(all);
            }
        }

        async void ShelfSendTo(object sender, RoutedEventArgs e)
        {
            var tag = (sender as MenuItem)?.Tag as string;
            var paths = SelectedPaths;
            if (tag == null || paths.Length == 0) return;
            await SendToTablet(paths, tag == "*" ? null : new[] { tag });
        }

        void Shelf_Open(object s, RoutedEventArgs e) => OpenItems(SelectedItems);
        void Shelf_Copy(object s, RoutedEventArgs e) => CopySelected();
        void Shelf_OpenExplorer(object s, RoutedEventArgs e) { if (Selected != null) OpenPath(Selected.Path); }

        void Shelf_ShowInFolder(object s, RoutedEventArgs e)
        {
            if (Selected == null) return;
            Process.Start("explorer.exe", $"/select,\"{Selected.Path}\"");
        }

        void Shelf_AddFromFolder(object s, RoutedEventArgs e)
        {
            var paths = SelectedPaths;
            int before = _shelf.Count;
            foreach (var p in paths) AddToShelf(p, save: false);
            SaveShelf();
            TabletStatus.Text = $"{_shelf.Count - before} öğe rafa eklendi";
        }

        /// <summary>Seçili öğeleri raftan kaldırır (dosyalar diskten silinmez). Ctrl+Z ile geri alınır.</summary>
        void RemoveSelected()
        {
            if (InFolder) return;
            var sel = SelectedItems;
            if (sel.Count == 0) return;
            var rec = sel.Select(x => (_shelf.IndexOf(x), x.Path)).OrderBy(t => t.Item1).ToList();
            foreach (var x in sel) _shelf.Remove(x);
            _undo.Push(rec);
            SaveShelf();
            TabletStatus.Text = $"{sel.Count} öğe raftan kaldırıldı (Ctrl+Z: geri al)";
        }

        void UndoRemove()
        {
            if (_undo.Count == 0) { TabletStatus.Text = "Geri alınacak bir şey yok"; return; }
            var rec = _undo.Pop();
            ShelfList.SelectedItems.Clear();
            int n = 0;
            foreach (var (idx, path) in rec)
            {
                if (!Exists(path)) continue; // dosya bu arada silinmiş
                if (_shelf.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                var it = new ShelfItem(path);
                _shelf.Insert(Math.Min(idx, _shelf.Count), it);
                ShelfList.SelectedItems.Add(it);
                n++;
            }
            SaveShelf();
            TabletStatus.Text = $"{n} öğe geri geldi";
        }

        void Shelf_Remove(object s, RoutedEventArgs e) => RemoveSelected();

        void Shelf_Clear(object s, RoutedEventArgs e)
        {
            if (InFolder) return;
            ShelfList.SelectAll();
            RemoveSelected();
        }

        // ---------- Fare: seçim, çift tık, sürükleme ----------
        void Shelf_MouseEnter(object sender, MouseEventArgs e)
        {
            // Tessa zaten öndeyse klavye kısayolları tıklamadan çalışsın; başka programdan odak çalmaz
            if (IsActive && !(Keyboard.FocusedElement is TextBox) && !ShelfList.IsKeyboardFocusWithin) ShelfList.Focus();
        }

        ListBoxItem ItemAt(object originalSource) =>
            originalSource is DependencyObject d ? ItemsControl.ContainerFromElement(ShelfList, d) as ListBoxItem : null;

        void Shelf_PreviewDown(object sender, MouseButtonEventArgs e)
        {
            var cont = ItemAt(e.OriginalSource);
            var item = cont == null ? null : ShelfList.ItemContainerGenerator.ItemFromContainer(cont) as ShelfItem;
            _dragStart = e.GetPosition(null);
            _keepSel = false;
            _dragItem = item;
            if (!ShelfList.IsKeyboardFocusWithin) ShelfList.Focus();

            if (item == null)
            {
                // Boş alan: seçimi kaldır ve seçim dikdörtgenini başlat
                e.Handled = true;
                if (e.ClickCount == 1) StartBand(e);
                return;
            }
            var mods = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift);
            if (e.ClickCount == 2 && mods == 0)
            {
                e.Handled = true;
                _dragItem = null;
                OpenItems(new List<ShelfItem> { item });
                return;
            }
            // Birden çok öğe seçiliyken seçili birine basınca seçim bozulmasın (hepsini birlikte sürükle)
            if (cont.IsSelected && ShelfList.SelectedItems.Count > 1 && mods == 0)
            {
                _keepSel = true;
                e.Handled = true;
            }
        }

        void Shelf_PreviewUp(object sender, MouseButtonEventArgs e)
        {
            // Sürükleme olmadan bırakıldıysa seçimi tek öğeye indir
            if (_keepSel && _dragItem != null)
            {
                var it = _dragItem;
                ShelfList.SelectedItems.Clear();
                ShelfList.SelectedItems.Add(it);
            }
            _keepSel = false;
            _dragItem = null;
        }

        void Shelf_PreviewRightDown(object sender, MouseButtonEventArgs e)
        {
            var cont = ItemAt(e.OriginalSource);
            if (cont == null) { ShelfList.UnselectAll(); return; } // boşa sağ tık: seçim kalkar
            // Çoklu seçimde seçili birine sağ tık: seçim korunur (menü hepsine uygulanır)
            if (cont.IsSelected && ShelfList.SelectedItems.Count > 1) e.Handled = true;
        }

        void Shelf_PreviewMove(object sender, MouseEventArgs e)
        {
            if (_dragItem == null || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(null) - _dragStart;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            var item = _dragItem;
            _dragItem = null;
            var sel = SelectedItems;
            var paths = (sel.Contains(item) ? sel : new List<ShelfItem> { item }).Select(x => x.Path).Where(Exists).ToArray();
            if (paths.Length == 0) return;

            // Ada sürükleme bitene kadar kapanmaz (_draggingOut, TryCollapse ve Guard'da)
            _draggingOut = true;
            try { DragDrop.DoDragDrop(ShelfList, MakeFileData(paths), DragDropEffects.Copy); }
            catch (Exception ex) { TabletStatus.Text = "Sürükleme hatası: " + ex.Message; }
            finally
            {
                _draggingOut = false;
                _keepSel = false;
                _collapse.Start();
            }
        }

        // ---------- Seçim dikdörtgeni ----------
        ScrollViewer ShelfScroll()
        {
            if (_shelfSv != null) return _shelfSv;
            DependencyObject o = ShelfList;
            var q = new Queue<DependencyObject>();
            q.Enqueue(o);
            while (q.Count > 0)
            {
                var x = q.Dequeue();
                if (x is ScrollViewer sv) return _shelfSv = sv;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(x); i++) q.Enqueue(VisualTreeHelper.GetChild(x, i));
            }
            return null;
        }

        double ShelfOffset => ShelfScroll()?.VerticalOffset ?? 0;

        void StartBand(MouseButtonEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) ShelfList.UnselectAll();
            _bandBase = new HashSet<object>(ShelfList.SelectedItems.Cast<object>());
            var p = e.GetPosition(ShelfBand);
            _bandStart = new Point(p.X, p.Y + ShelfOffset);
            _banding = true;
            // Fareyi Canvas yakalar: ListBox'ın kendi "basılı tutup seçme" davranışı karışmasın
            Mouse.Capture(ShelfBand, CaptureMode.Element);
        }

        void Band_Move(object sender, MouseEventArgs e)
        {
            if (!_banding) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndBand(); return; }
            var p = e.GetPosition(ShelfBand);
            // Kenara gelince kaydır
            var sv = ShelfScroll();
            if (sv != null)
            {
                if (p.Y < 0) sv.ScrollToVerticalOffset(sv.VerticalOffset - 12);
                else if (p.Y > ShelfBand.ActualHeight) sv.ScrollToVerticalOffset(sv.VerticalOffset + 12);
            }
            double off = ShelfOffset;
            var cur = new Point(p.X, p.Y + off);
            var r = new Rect(_bandStart, cur);
            if (BandRect.Visibility != Visibility.Visible && r.Width < 3 && r.Height < 3) return;

            BandRect.Visibility = Visibility.Visible;
            Canvas.SetLeft(BandRect, r.X);
            Canvas.SetTop(BandRect, r.Y - off);
            BandRect.Width = r.Width;
            BandRect.Height = r.Height;

            var want = new HashSet<object>(_bandBase);
            foreach (var item in ShelfList.Items)
            {
                if (!(ShelfList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem c) || !c.IsVisible) continue;
                var b = c.TransformToVisual(ShelfBand).TransformBounds(new Rect(c.RenderSize));
                b.Offset(0, off);
                if (b.IntersectsWith(r)) want.Add(item);
            }
            var have = new HashSet<object>(ShelfList.SelectedItems.Cast<object>());
            foreach (var it in have) if (!want.Contains(it)) ShelfList.SelectedItems.Remove(it);
            foreach (var it in want) if (!have.Contains(it)) ShelfList.SelectedItems.Add(it);
        }

        void Band_Up(object sender, MouseButtonEventArgs e) { if (_banding) { e.Handled = true; EndBand(); } }

        void Band_Lost(object sender, MouseEventArgs e)
        {
            _banding = false;
            BandRect.Visibility = Visibility.Collapsed;
        }

        void EndBand()
        {
            _banding = false;
            BandRect.Visibility = Visibility.Collapsed;
            if (Mouse.Captured == ShelfBand) Mouse.Capture(null);
        }

        // ---------- Klasör gönderme ----------
        /// <summary>
        /// Gönderilecek dosya listesi: klasörlerin içindeki dosyalar (alt klasörler dahil). Toplam 50'den fazlaysa
        /// adada "Tek tek / Zip olarak" sorulur (15 sn cevap yoksa tek tek). Zip'ler temps'teki klasörlerde oluşur.
        /// </summary>
        async Task<List<string>> ResolveSendList(List<string> input, List<string> temps)
        {
            var files = input.Where(File.Exists).ToList();
            var dirs = input.Where(Directory.Exists).ToList();
            if (dirs.Count == 0) return files;

            TabletStatus.Text = "Klasör taranıyor...";
            var inner = await Task.Run(() => dirs.Select(d => (Dir: d, Files: FilesUnder(d))).ToList());
            int total = inner.Sum(x => x.Files.Count);
            bool zip = total > ZipAskOver &&
                await AskAsync($"Klasörde {total} dosya var. Tek tek mi, zip olarak mı gönderilsin?", "Zip olarak", "Tek tek");
            if (!zip)
            {
                files.AddRange(inner.SelectMany(x => x.Files));
                return files;
            }
            foreach (var (dir, list) in inner)
            {
                if (list.Count == 0) continue;
                var name = NameOf(dir);
                foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                TabletStatus.Text = "Zip hazırlanıyor: " + name;
                var work = Path.Combine(Path.GetTempPath(), "Tessa-zip-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                temps.Add(work);
                var zipPath = Path.Combine(work, name + ".zip");
                _preparing++;
                UpdateBusy();
                try { await Task.Run(() => MakeZip(dir, list, zipPath)); }
                finally { _preparing--; UpdateBusy(); }
                files.Add(zipPath);
            }
            return files;
        }

        static List<string> FilesUnder(string dir)
        {
            try
            {
                var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                return Directory.EnumerateFiles(dir, "*", opt).ToList();
            }
            catch { return new List<string>(); }
        }

        /// <summary>Zip'in içinde klasörün kendisi de durur (Fotoğraflar/...). Açılamayan dosya atlanır.</summary>
        static void MakeZip(string dir, List<string> files, string zipPath)
        {
            var baseDir = Path.GetDirectoryName(dir.TrimEnd('\\')) ?? dir;
            using var fs = File.Create(zipPath);
            using var za = new ZipArchive(fs, ZipArchiveMode.Create);
            foreach (var f in files)
            {
                try { za.CreateEntryFromFile(f, Path.GetRelativePath(baseDir, f).Replace('\\', '/'), CompressionLevel.Fastest); }
                catch { }
            }
        }

        static void DeleteTemps(List<string> temps)
        {
            foreach (var t in temps) { try { Directory.Delete(t, true); } catch { } }
            temps.Clear();
        }
    }
}
