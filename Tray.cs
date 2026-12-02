using System.Windows;
using WinForms = System.Windows.Forms;

namespace Tessa
{
    /// <summary>Bildirim alanı (saatin yanı) simgesi. Sağ tık: Ayarlar, Gizle/Göster, Çıkış. Çift tık: Gizle/Göster.</summary>
    sealed class Tray : IDisposable
    {
        readonly WinForms.NotifyIcon _icon;
        readonly System.Drawing.Icon _ico;
        readonly WinForms.ToolStripMenuItem _toggle;
        readonly MainWindow _w;

        public Tray(MainWindow w)
        {
            _w = w;
            // Exe'ye gömülü Tessa.ico'dan, ekranın küçük simge boyutunda (16 px, DPI'ya göre büyür)
            using (var s = Application.GetResourceStream(new Uri("pack://application:,,,/Tessa.ico")).Stream)
                _ico = new System.Drawing.Icon(s, WinForms.SystemInformation.SmallIconSize);

            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Ayarlar", null, (a, b) => _w.ShowSettingsFromTray());
            _toggle = new WinForms.ToolStripMenuItem("Gizle", null, (a, b) => Toggle());
            menu.Items.Add(_toggle);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Çıkış", null, (a, b) => Application.Current.Shutdown());
            menu.Opening += (a, b) => _toggle.Text = _w.IsVisible ? "Gizle" : "Göster";

            _icon = new WinForms.NotifyIcon { Icon = _ico, Text = "Tessa", ContextMenuStrip = menu, Visible = true };
            _icon.DoubleClick += (a, b) => Toggle();
        }

        void Toggle()
        {
            if (_w.IsVisible) _w.Hide();
            else _w.ShowFromTray();
        }

        public void Dispose()
        {
            _icon.Visible = false; // kapanınca saatin yanında hayalet simge kalmasın
            _icon.Dispose();
            _ico.Dispose();
        }
    }
}
