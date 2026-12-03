using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessa
{
    /// <summary>
    /// Raf sekmesindeki cihaz kartları ve Ayarlar'daki cihaz listesi. Cihaz türü (telefon/tablet) diye bir ayrım yok.
    /// Kartların yeri sabit: DeviceGrid'de koddan hesaplanır (LayoutCards), kaydırma yok, en fazla 4 cihaz.
    ///  - Yan yana: tek sıra; sığmazsa hepsi orantılı küçülür (en az CardMinW).
    ///  - Alt alta: 1-2 cihaz üst üste, 3-4 cihaz 2x2 ızgara.
    /// Kullanıcı sadece genişliği değiştirir (sol alt köşedeki tutamaç; kartlar sağa yaslı olduğu için sol kenar fareyi izler).
    /// </summary>
    public partial class MainWindow
    {
        const double CardGap = 8, CardMinW = 100, CardMaxW = 420;
        const double DevAreaMax = 744 - 260 - 10; // açık ada içi - rafa bırakılan en az genişlik - ara boşluk
        const int NoteSeconds = 4;

        readonly DispatcherTimer _noteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(NoteSeconds) };

        // ---------- Kısa mesajlar ----------
        /// <summary>Raf başlığının yanında birkaç saniyelik mesaj (eski alttaki durum satırının yerine).</summary>
        void Note(string msg)
        {
            ShelfNote.Text = msg ?? "";
            _noteTimer.Stop();
            _noteTimer.Tick -= NoteTimer_Tick;
            _noteTimer.Tick += NoteTimer_Tick;
            _noteTimer.Start();
        }

        void NoteTimer_Tick(object s, EventArgs e) { _noteTimer.Stop(); ShelfNote.Text = ""; }

        /// <summary>Kartın durum satırında birkaç saniyelik mesaj. tokens null = bütün kartlar.</summary>
        void CardNote(IEnumerable<string> tokens, string msg, int seconds = NoteSeconds)
        {
            var set = tokens == null ? null : new HashSet<string>(tokens);
            foreach (var c in _cards)
            {
                if (set != null && !set.Contains(c.Token)) continue;
                c.Note = msg;
                c.NoteUntil = DateTime.Now.AddSeconds(seconds);
                c.Recv = 0;
            }
            RefreshBridgeUi();
        }

        /// <summary>Cihazdan dosya geldi: o cihazın kartında "1 dosya geldi" (art arda gelirse sayı artar).</summary>
        void CardReceived(string token)
        {
            var c = _cards.FirstOrDefault(x => x.Token == token);
            if (c == null) return;
            int n = DateTime.Now < c.NoteUntil && c.Recv > 0 ? c.Recv + 1 : 1;
            c.Note = n + " dosya geldi";
            c.NoteUntil = DateTime.Now.AddSeconds(NoteSeconds);
            c.Recv = n;
            RefreshBridgeUi();
        }

        // ---------- Durum ----------
        void RefreshBridgeUi()
        {
            var snap = _bridge.Snapshot();
            bool paired = snap.Count > 0;
            // Ayarlar > Genel > Cihazlar: cihazlar alt alta, sonra kod / PC adresi / parmak izi
            RenderDeviceList(snap);
            // Dolu olsa da kod görünür: eşleşmiş bir cihaz (ör. uygulama yeniden kurulunca) yeniden eşleşebilir
            string st = (paired ? "Yeni cihaz kodu: " : "Eşleşme kodu: ") + _bridge.PairCode + "\nPC: " + BridgeServer.LocalIps();
            if (snap.Count >= BridgeServer.MaxDevices)
                st += $"\nEn fazla {BridgeServer.MaxDevices} cihaz eşleşebilir. Yeni cihaz için önce birini kaldır.";
            if (SyncStatus.Text != st) SyncStatus.Text = st;
            var fp = string.IsNullOrEmpty(_bridge.FingerprintShort) ? "" : "Güvenlik parmak izi: " + _bridge.FingerprintShort + "  (kopyala)";
            if (FpText.Text != fp) FpText.Text = fp;
            FpText.Visibility = fp.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            // Raf sekmesindeki cihaz kartları
            var key = string.Join("|", snap.Select(d => d.Token + ":" + d.Name));
            if (key != _cardsKey) { _cardsKey = key; RebuildDeviceCards(snap); }
            foreach (var c in _cards)
            {
                var d = snap.FirstOrDefault(x => x.Token == c.Token);
                if (d == null) continue;
                string s2;
                if (DateTime.Now < c.NoteUntil && !string.IsNullOrEmpty(c.Note)) s2 = c.Note;
                else
                {
                    c.Recv = 0;
                    s2 = d.Online ? "Bağlı" : "Bekleniyor";
                    if (d.Pending > 0) s2 += $" · {d.Pending} sırada";
                    if (d.PdfBusy > 0 || PdfPreparingFor(d.Token)) s2 = "PDF hazırlanıyor";
                    if (!string.IsNullOrEmpty(d.Model)) s2 = d.Model + " · " + s2;
                }
                if (c.StatusTb.Text != s2) { c.StatusTb.Text = s2; c.StatusTb.ToolTip = s2; }
                if (c.Auto.IsChecked != d.AutoSend) c.Auto.IsChecked = d.AutoSend;
                UpdateXferUi(c, d);
            }
        }

        string _listKey;

        /// <summary>Ayarlar'da her cihaz için ad + durum + Kaldır; sadece bir şey değişince yeniden çizer.</summary>
        void RenderDeviceList(List<BridgeServer.DeviceInfo> snap)
        {
            var key = string.Join("|", snap.Select(d => $"{d.Token}:{d.Name}:{d.Model}:{d.Online}:{d.Pending}"));
            if (key == _listKey) return;
            _listKey = key;
            DeviceList.Children.Clear();
            foreach (var d in snap)
            {
                var tok = d.Token;
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
                var rm = new Button { Content = "Kaldır", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Bu cihazın eşleşmesini siler" };
                rm.SetResourceReference(FrameworkElement.StyleProperty, "PillBtn");
                rm.Click += (s, e) => RemoveDevice(tok);
                DockPanel.SetDock(rm, Dock.Right);
                row.Children.Add(rm);
                var box = new StackPanel();
                box.Children.Add(new TextBlock { Text = d.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                var st = new TextBlock
                {
                    Text = (string.IsNullOrEmpty(d.Model) ? "" : d.Model + " · ")
                        + (d.Online ? "Bağlı" : "Bekleniyor (kapalı ya da ağda değil)") + (d.Pending > 0 ? $" · {d.Pending} dosya sırada" : ""),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                };
                st.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                box.Children.Add(st);
                row.Children.Add(box);
                DeviceList.Children.Add(row);
            }
            BindFonts(DeviceList);
        }

        void RemoveDevice(string token)
        {
            var name = _bridge.Snapshot().FirstOrDefault(x => x.Token == token)?.Name ?? "Cihaz";
            bool ok;
            _confirming = true;
            try { ok = Confirm.Ask(this, $"\"{name}\" eşleşmesi silinecek. Tekrar kullanmak için yeniden eşleştirmen gerekecek. Emin misin?", "Kaldır"); }
            finally { _confirming = false; }
            if (!ok) return;
            _bridge.Remove(token);
            _sel.Remove(token);
            _cardsKey = "";
            RefreshBridgeUi();
            Note(name + " kaldırıldı");
        }

        // ---------- Düzen ----------
        void CardLayout_Click(object s, RoutedEventArgs e)
        {
            _settings.CardLayout = (s as Button)?.Tag as string == "Stack" ? "Stack" : "Side";
            _settings.Save();
            UpdateLayoutBtns();
            LayoutCards();
        }

        void UpdateLayoutBtns()
        {
            bool stack = _settings.CardLayout == "Stack";
            LayoutSideBtn.SetResourceReference(FrameworkElement.StyleProperty, stack ? "PillBtn" : "AccentBtn");
            LayoutStackBtn.SetResourceReference(FrameworkElement.StyleProperty, stack ? "AccentBtn" : "PillBtn");
        }

        double CardW(string token) => Math.Clamp(_settings.Devices.FirstOrDefault(z => z.Token == token)?.W ?? 150, CardMinW, CardMaxW);

        /// <summary>Kartları DeviceGrid'e yerleştirir. Sadece cihaz listesi, düzen ya da genişlik değişince çağrılır.</summary>
        void LayoutCards()
        {
            DeviceGrid.Children.Clear();
            DeviceGrid.RowDefinitions.Clear();
            DeviceGrid.ColumnDefinitions.Clear();
            int n = _cards.Count;
            NoDeviceHint.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (n == 0) return;

            bool stack = _settings.CardLayout == "Stack";
            int cols = !stack ? n : n <= 2 ? 1 : 2;
            int rows = (n + cols - 1) / cols;

            var colW = new double[cols];
            for (int i = 0; i < n; i++) colW[i % cols] = Math.Max(colW[i % cols], CardW(_cards[i].Token));
            double gaps = CardGap * (cols - 1), sum = colW.Sum();
            if (sum + gaps > DevAreaMax)
            {
                double k = (DevAreaMax - gaps) / sum;
                for (int c = 0; c < cols; c++) colW[c] = Math.Max(CardMinW, Math.Floor(colW[c] * k));
            }

            for (int c = 0; c < cols; c++) DeviceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colW[c] + (c < cols - 1 ? CardGap : 0)) });
            for (int r = 0; r < rows; r++) DeviceGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i < n; i++)
            {
                var cd = _cards[i];
                int c = i % cols, r = i / cols;
                cd.Root.Width = colW[c];
                cd.Root.Height = double.NaN;
                cd.Root.VerticalAlignment = VerticalAlignment.Stretch;
                cd.Root.HorizontalAlignment = HorizontalAlignment.Left;
                cd.Root.Margin = new Thickness(0, 0, c < cols - 1 ? CardGap : 0, r < rows - 1 ? CardGap : 0);
                Grid.SetColumn(cd.Root, c);
                Grid.SetRow(cd.Root, r);
                SetCompact(cd, rows > 1 || colW[c] < 120, colW[c] < 130);
                DeviceGrid.Children.Add(cd.Root);
            }
        }

        /// <summary>Küçük kart: daha az boşluk, "Dosyayı buraya bırak" yazısı gizli (kartın tamamı yine bırakma alanı).</summary>
        static void SetCompact(DevCard cd, bool on, bool narrow)
        {
            cd.Compact = on;
            cd.Auto.Content = narrow ? "Oto SS" : "Otomatik SS";
            cd.Root.Padding = on ? new Thickness(8, 5, 8, 5) : new Thickness(10, 8, 10, 8);
            cd.Zone.Margin = on ? new Thickness(0, 3, 0, 3) : new Thickness(0, 6, 0, 6);
            if (cd.Tx.Visibility != Visibility.Visible) cd.Hint.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---------- Kartlar ----------
        void UpdateXferUi(DevCard c, BridgeServer.DeviceInfo d)
        {
            bool has = d.XState != 0;
            c.Tx.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            c.Hint.Visibility = has || c.Compact ? Visibility.Collapsed : Visibility.Visible;
            if (!has) return;
            double frac = d.XTotal > 0 ? Math.Min(1.0, (double)d.XDone / d.XTotal) : 0;
            c.TxScale.ScaleX = d.XState == 2 ? 1 : frac;
            c.TxName.Text = d.XName;
            c.TxClose.Visibility = d.XState == 1 ? Visibility.Collapsed : Visibility.Visible;
            string info;
            if (d.XState == 2) info = d.XUp ? "Alındı" : "Gönderim tamamlandı";
            else if (d.XState == 3) info = string.IsNullOrEmpty(d.XMsg) ? "Kesildi" : d.XMsg;
            else
            {
                double secs = (DateTime.UtcNow.Ticks - d.XStarted) / (double)TimeSpan.TicksPerSecond;
                double speed = secs > 0.5 ? d.XDone / secs : 0;
                info = (d.XUp ? "Alınıyor " : "Gönderiliyor ") + (int)(frac * 100) + "%";
                if (!c.Compact) info += "\n" + FmtSize(d.XDone) + " / " + FmtSize(d.XTotal);
                if (speed > 1 && !c.Compact) info += "\n" + (speed / 1048576).ToString("0.0") + " MB/sn · " + FmtTime((d.XTotal - d.XDone) / speed);
            }
            if (c.TxInfo.Text != info) c.TxInfo.Text = info;
        }

        void RebuildDeviceCards(List<BridgeServer.DeviceInfo> list)
        {
            _cards.Clear();
            var icons = (FontFamily)FindResource("Icons");

            foreach (var d in list)
            {
                var tok = d.Token;
                var root = new Border
                {
                    CornerRadius = new CornerRadius(16),
                    BorderThickness = new Thickness(1.5),
                    Padding = new Thickness(10, 8, 10, 8),
                    AllowDrop = true,
                    ToolTip = null,
                };
                root.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                root.SetResourceReference(Border.BorderBrushProperty, "AccentStrong");
                void HiOn()
                {
                    root.SetResourceReference(Border.BackgroundProperty, "AccentStrong");
                    root.SetResourceReference(Border.BorderBrushProperty, "Accent");
                    root.BorderThickness = new Thickness(3);
                }
                root.MouseLeftButtonUp += (s, e) =>
                {
                    if (_sel.Contains(tok)) _sel.Remove(tok); else _sel.Add(tok);
                    UpdateSelUi();
                };
                root.ContextMenu = CardMenu(tok); // Metin gönder, Adı değiştir
                // Bırakma hedefi: dışarıdan (Explorer) ve Tessa'nın kendi rafından gelen dosyaları kabul eder
                root.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) HiOn(); };
                root.DragOver += (s, e) =>
                {
                    bool ok = e.Data.GetDataPresent(DataFormats.FileDrop);
                    e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
                    e.Handled = true;
                    if (ok) HiOn();
                };
                root.DragLeave += (s, e) =>
                {
                    var p = e.GetPosition(root);
                    if (p.X >= 0 && p.Y >= 0 && p.X <= root.ActualWidth && p.Y <= root.ActualHeight) return; // kartın içinde başka öğeye geçti
                    UpdateSelUi();
                };
                root.Drop += async (s, e) =>
                {
                    e.Handled = true; // rafa eklenmesin
                    _dragOver = false;
                    UpdateSelUi();
                    if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                    {
                        e.Effects = DragDropEffects.Copy;
                        var arr = files.ToArray();
                        // Raftan sürüklemede DoDragDrop bitmeden uzun iş başlatma: kaynak uygulama beklemesin
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        await SendToDevices(arr, new[] { tok });
                    }
                };

                var content = new Grid();
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var head = new DockPanel();
                var edit = new Button { Content = "", FontSize = 11, Margin = new Thickness(4, 0, 0, 0), ToolTip = "Adı değiştir" };
                edit.SetResourceReference(FrameworkElement.StyleProperty, "PillBtn");
                edit.FontFamily = icons;
                edit.Click += (s, e) => RenameDevice(tok);
                DockPanel.SetDock(edit, Dock.Right);
                head.Children.Add(edit);
                var nameTb = new TextBlock
                {
                    Text = d.Name,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = d.Name,
                };
                head.Children.Add(nameTb);
                content.Children.Add(head);

                var status = new TextBlock { FontSize = 10, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Text = d.Online ? "Bağlı" : "Bekleniyor" };
                status.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                Grid.SetRow(status, 1);
                content.Children.Add(status);

                // Bırakma alanı: kartın boş kalan tüm yerini doldurur
                var zone = new Grid { Margin = new Thickness(0, 6, 0, 6), ClipToBounds = true };
                var rect = new System.Windows.Shapes.Rectangle
                {
                    RadiusX = 10,
                    RadiusY = 10,
                    StrokeThickness = 1.2,
                    StrokeDashArray = new DoubleCollection { 3, 3 },
                    Fill = Brushes.Transparent,
                };
                rect.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentStrong");
                zone.Children.Add(rect);
                var hint = new TextBlock
                {
                    Text = "Dosyayı\nburaya bırak",
                    FontSize = 10,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                zone.Children.Add(hint);

                // Büyük dosya aktarımı: ilerleme çubuğu (100 MB altında hiç görünmez)
                var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 4, 8, 4), Visibility = Visibility.Collapsed };
                var txTitle = new DockPanel();
                var txClose = new Button { Content = "", FontFamily = icons, FontSize = 9, Width = 20, Height = 20, ToolTip = "Kapat", Visibility = Visibility.Collapsed };
                txClose.SetResourceReference(FrameworkElement.StyleProperty, "IconBtn");
                txClose.Margin = new Thickness(4, 0, 0, 0);
                txClose.Click += (s, e) => { _bridge.ClearXfer(tok); RefreshBridgeUi(); };
                DockPanel.SetDock(txClose, Dock.Right);
                var txName = new TextBlock { FontSize = 10, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                txTitle.Children.Add(txClose);
                txTitle.Children.Add(txName);
                tx.Children.Add(txTitle);
                var txBar = new Grid { Height = 6, Margin = new Thickness(0, 5, 0, 4) };
                var txTrack = new Border { CornerRadius = new CornerRadius(3) };
                txTrack.SetResourceReference(Border.BackgroundProperty, "BtnHover");
                var txScale = new ScaleTransform(0, 1);
                var txFill = new Border { CornerRadius = new CornerRadius(3), RenderTransformOrigin = new Point(0, 0.5), RenderTransform = txScale };
                txFill.SetResourceReference(Border.BackgroundProperty, "Accent");
                txBar.Children.Add(txTrack);
                txBar.Children.Add(txFill);
                tx.Children.Add(txBar);
                var txInfo = new TextBlock { FontSize = 10, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left };
                txInfo.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
                tx.Children.Add(txInfo);
                zone.Children.Add(tx);
                Grid.SetRow(zone, 2);
                content.Children.Add(zone);

                var auto = new CheckBox
                {
                    Content = "Otomatik SS",
                    IsChecked = d.AutoSend,
                    ToolTip = "Açıkken Win+Shift+S ile aldığın ekran görüntüsü bu cihaza kendiliğinden gider",
                };
                auto.SetResourceReference(FrameworkElement.StyleProperty, "Toggle");
                auto.Click += (s, e) =>
                {
                    _bridge.SetAuto(tok, auto.IsChecked == true);
                    Note(auto.IsChecked == true ? "Otomatik SS açık: " + d.Name : "Otomatik SS kapalı: " + d.Name);
                };
                Grid.SetRow(auto, 3);
                content.Children.Add(auto);

                // Sol alt köşeden sürükleyerek genişlik ayarı (kartlar sağa yaslı: sol kenar fareyi izler).
                // Alt alta düzende bütün kartlar aynı genişlikte olur.
                var thumb = new Thumb
                {
                    Width = 18,
                    Height = 18,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(-6, 0, 0, -4),
                    Cursor = Cursors.SizeWE,
                    Background = Brushes.Transparent,
                    ToolTip = "Sürükleyerek kartın genişliğini ayarla",
                    Template = ThumbTemplate(),
                };
                thumb.PreviewMouseLeftButtonUp += (s, e) => e.Handled = true; // boyutlandırma seçimi değiştirmesin
                var grip = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 4,5 L 13,14 M 4,10 L 8,14"),
                    StrokeThickness = 1.6,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    IsHitTestVisible = false,
                    Width = 18,
                    Height = 18,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(-6, 0, 0, -4),
                    Opacity = 0.7,
                };
                grip.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "SubFg");
                thumb.DragDelta += (s, e) =>
                {
                    double w = Math.Clamp((double.IsNaN(root.Width) ? root.ActualWidth : root.Width) - e.HorizontalChange, CardMinW, CardMaxW);
                    bool stack = _settings.CardLayout == "Stack";
                    foreach (var p in _settings.Devices)
                        if (stack || p.Token == tok) p.W = w;
                    LayoutCards();
                };
                thumb.DragCompleted += (s, e) => _settings.Save();

                var sp = new Grid();
                sp.Children.Add(content);
                sp.Children.Add(grip);
                sp.Children.Add(thumb);

                root.Child = sp;
                _cards.Add(new DevCard { Token = tok, NameTb = nameTb, StatusTb = status, Auto = auto, Root = root, Zone = zone, Hint = hint, Tx = tx, TxName = txName, TxInfo = txInfo, TxFill = txFill, TxScale = txScale, TxClose = txClose });
            }
            _sel.RemoveWhere(t => !list.Any(d => d.Token == t));
            foreach (var c in _cards) { BindFonts(c.Root); c.Root.SetResourceReference(Border.CornerRadiusProperty, "RDev"); }
            LayoutCards();
            UpdateSelUi();
        }

        static ControlTemplate ThumbTemplate()
        {
            var f = new FrameworkElementFactory(typeof(Border));
            f.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            return new ControlTemplate(typeof(Thumb)) { VisualTree = f };
        }

        /// <summary>Seçili cihaz kartlarını vurgular; Ctrl+V seçili cihazlara gider.</summary>
        void UpdateSelUi()
        {
            foreach (var cd in _cards)
            {
                bool on = _sel.Contains(cd.Token);
                cd.Root.BorderThickness = new Thickness(on ? 3 : 1.5);
                cd.Root.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "AccentStrong");
                cd.Root.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                cd.Hint.Text = on ? "Seçili\nCtrl+V buraya gider" : "Dosyayı\nburaya bırak";
            }
        }
    }
}
