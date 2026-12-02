using System.Windows;

namespace Tessa
{
    public partial class App : Application
    {
        private static Mutex _mutex;
        Tray _tray;

        protected override void OnStartup(StartupEventArgs e)
        {
            _mutex = new Mutex(true, "Tessa_SingleInstance", out bool isNew);
            if (!isNew) { Shutdown(); return; }
            base.OnStartup(e);
            var w = new MainWindow();
            MainWindow = w;
            w.Show();
            _tray = new Tray(w);
            Shortcut.Ensure();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _tray?.Dispose();
            base.OnExit(e);
        }
    }
}
