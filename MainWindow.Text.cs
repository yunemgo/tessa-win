using System.Media;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Tessa
{
    /// <summary>
    /// İki yönlü metin gönderme.
    ///  - PC'den: Ctrl+V / Ctrl+Alt+V (panoda dosya ya da görsel yoksa metin) ve cihaz kartının sağ tık menüsü "Metin gönder".
    ///    Hedef: seçili kart(lar); yoksa bağlı tek cihaz; birden fazlaysa adada "Hangi cihaza?" (Otomatik SS kuralı metinde kullanılmaz).
    ///  - Cihazdan: POST /text, metin panoya kopyalanır, adada "Metin kopyalandı".
    /// </summary>
    public partial class MainWindow
    {
        ContextMenu _cardMenu;
        TaskCompletionSource<int> _askChoice;

        /// <summary>Panodaki düz metin (yoksa ya da boşsa null).</summary>
        static string ClipboardText()
        {
            for (int i = 0; i < 4; i++)
            {
                try { return Clipboard.ContainsText() && !string.IsNullOrEmpty(Clipboard.GetText()) ? Clipboard.GetText() : null; }
                catch { System.Threading.Thread.Sleep(60); }
            }
            return null;
        }

        /// <summary>Word/Excel/PowerPoint kopyası: panoda hem metin hem görsel olur; metin gönderilmeli.</summary>
        static bool ClipboardIsOffice()
        {
            try
            {
                return Clipboard.ContainsData("Rich Text Format") || Clipboard.ContainsData("XML Spreadsheet")
                    || Clipboard.ContainsData("Csv") || Clipboard.ContainsData("PowerPoint 12.0 Internal Shapes");
            }
            catch { return false; }
        }

        /// <summary>Ada açıksa raf başlığında, kapalıysa adada kısa duyuru.</summary>
        void Say(string msg)
        {
            if (_expanded) Note(msg);
            else Announce(msg);
        }

        /// <summary>Metin hedefi: seçili kartlar; yoksa bağlı cihazlar (hiçbiri bağlı değilse eşleşmiş hepsi) içinden tek ise o, çoksa sorulur.</summary>
        async Task<string[]> TextTargetsAsync()
        {
            var snap = _bridge.Snapshot();
            var chosen = snap.Where(d => _sel.Contains(d.Token)).Select(d => d.Token).ToArray();
            if (chosen.Length > 0) return chosen;
            var online = snap.Where(d => d.Online).ToList();
            var pool = online.Count > 0 ? online : snap;
            if (pool.Count == 0) return null;
            if (pool.Count == 1) return new[] { pool[0].Token };
            int k = await AskChoiceAsync("Metin hangi cihaza gitsin?", pool.Select(d => d.Name).ToList());
            return k < 0 ? Array.Empty<string>() : new[] { pool[k].Token };
        }

        /// <summary>Metni gönderir. tokens null ise hedef TextTargetsAsync ile bulunur.</summary>
        async Task SendTextAsync(string text, IEnumerable<string> tokens = null)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!_bridge.IsPaired) { Say("Önce bir cihaz eşleştir"); return; }
            if (Encoding.UTF8.GetByteCount(text) > BridgeServer.MaxText) { Say("Metin çok uzun (en fazla 1 MB)"); return; }
            var tk = tokens?.ToArray() ?? await TextTargetsAsync();
            if (tk == null || tk.Length == 0) return; // vazgeçildi
            await Task.Run(() => _bridge.EnqueueText(text, tk));
            var online = _bridge.Snapshot().Where(d => tk.Contains(d.Token)).All(d => d.Online);
            CardNote(tk, online ? "Metin gönderildi" : "Metin bağlanınca gidecek");
            if (!_expanded) Announce("Metin gönderildi");
        }

        /// <summary>Kartın sağ tık menüsü: "Metin gönder" (panodaki metinle dolu kutu) ve "Adı değiştir".</summary>
        ContextMenu CardMenu(string token)
        {
            var send = new MenuItem { Header = "Metin gönder..." };
            send.Click += async (s, e) =>
            {
                var text = AskLongText("Metin gönder", ClipboardText() ?? "");
                if (!string.IsNullOrEmpty(text)) await SendTextAsync(text, new[] { token });
            };
            var ren = new MenuItem { Header = "Adı değiştir..." };
            ren.Click += (s, e) => RenameDevice(token);
            var m = new ContextMenu { Items = { send, ren } };
            m.Opened += (s, e) => _cardMenu = m;
            return m;
        }

        /// <summary>Çok satırlı metin kutusu (Gönder / Vazgeç). Ada bu sırada kapanmaz.</summary>
        string AskLongText(string title, string initial)
        {
            var tb = new TextBox
            {
                Text = initial, Width = 380, Height = 150, AcceptsReturn = true, AcceptsTab = true,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 12),
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(tb, "SendTextBox");
            var ok = new Button { Content = "Gönder", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(0, 0, 8, 0) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(ok, "SendTextOk");
            var cancel = new Button { Content = "Vazgeç", IsCancel = true, Padding = new Thickness(16, 4, 16, 4) };
            var hint = new TextBlock { Text = "Ctrl+Enter: gönder", Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(hint, Dock.Left);
            DockPanel.SetDock(cancel, Dock.Right);
            DockPanel.SetDock(ok, Dock.Right);
            row.Children.Add(hint); row.Children.Add(cancel); row.Children.Add(ok);
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(tb);
            sp.Children.Add(row);
            var w = new Window
            {
                Title = title, Content = sp, SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize,
                Topmost = true, ShowInTaskbar = false,
            };
            string result = null;
            ok.Click += (s, e) => { result = tb.Text; w.DialogResult = true; };
            tb.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
                { e.Handled = true; result = tb.Text; w.DialogResult = true; }
            };
            w.Loaded += (s, e) => { tb.Focus(); tb.SelectAll(); };
            _confirming = true;
            try { return w.ShowDialog() == true ? result : null; }
            finally { _confirming = false; }
        }

        /// <summary>Adada çok seçenekli soru (cihaz adları). Seçilenin sırası; Vazgeç ya da 15 sn = -1.</summary>
        async Task<int> AskChoiceAsync(string text, IList<string> options, string dismiss = "Vazgeç")
        {
            await _askLock.WaitAsync();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            try
            {
                ShowIfHidden();
                Expand();
                _askChoice = new TaskCompletionSource<int>();
                _ask = new TaskCompletionSource<bool>(); // ada açık kalsın; Vazgeç düğmesi bunu da bitirir
                int left = AskSeconds;
                AskPdfText.Text = text;
                AskYesBtn.Visibility = Visibility.Collapsed;
                AskMore.Children.Clear();
                for (int i = 0; i < options.Count; i++)
                {
                    int k = i;
                    var b = new Button { Content = options[i] };
                    b.SetResourceReference(StyleProperty, "AccentBtn");
                    System.Windows.Automation.AutomationProperties.SetAutomationId(b, "AskOpt" + i);
                    b.Click += (s, e) => _askChoice?.TrySetResult(k);
                    AskMore.Children.Add(b);
                }
                AskOrigBtn.Content = $"{dismiss} ({left})";
                AskBar.Visibility = Visibility.Visible;
                timer.Tick += (s, e) =>
                {
                    left--;
                    if (left <= 0) _askChoice?.TrySetResult(-1);
                    else AskOrigBtn.Content = $"{dismiss} ({left})";
                };
                timer.Start();
                return await _askChoice.Task;
            }
            finally
            {
                timer.Stop();
                _askChoice = null;
                _ask = null;
                AskMore.Children.Clear();
                AskYesBtn.Visibility = Visibility.Visible;
                AskBar.Visibility = Visibility.Collapsed;
                _collapse.Start();
                _askLock.Release();
            }
        }

        /// <summary>Cihazdan metin geldi: panoya kopyala, kartta ve adada "Metin kopyalandı".</summary>
        void OnTextReceived(string text, string token)
        {
            bool ok = false;
            for (int i = 0; i < 5 && !ok; i++)
            {
                try { Clipboard.SetDataObject(text, true); ok = true; }
                catch { System.Threading.Thread.Sleep(80); } // pano başka uygulamada kilitli olabilir
            }
            CardNote(new[] { token }, ok ? "Metin kopyalandı" : "Metin panoya kopyalanamadı");
            if (!ok) { Tray.Current?.Notify("Cihazdan gelen metin panoya kopyalanamadı"); return; }
            if (_fsHidden) return; // tam ekranda sessiz: metin panoda
            SystemSounds.Asterisk.Play();
            Say("Metin kopyalandı");
        }
    }
}
