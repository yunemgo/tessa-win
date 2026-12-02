using System.Windows;

namespace Tessa
{
    public partial class App : Application
    {
        private static Mutex _mutex;
        Tray _tray;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Güncellemeden sonra açıldıysak eski sürecin kapanmasını bekle (tek örnek kilidi ve port serbest kalsın)
            Updater.OnStartup(e.Args);
            _mutex = new Mutex(true, DevMode.On ? "Tessa_SingleInstance_Dev" : "Tessa_SingleInstance", out bool isNew);
            if (!isNew) { Shutdown(); return; }
            base.OnStartup(e);
            var w = new MainWindow();
            MainWindow = w;
            w.Show();
            _tray = new Tray(w);
            if (!DevMode.On) Shortcut.Ensure();
            Tessa.Startup.Repair();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _tray?.Dispose();
            base.OnExit(e);
        }
    }
}
