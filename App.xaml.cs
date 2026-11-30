using System.Windows;

namespace Tessa
{
    public partial class App : Application
    {
        private static Mutex _mutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            _mutex = new Mutex(true, "Tessa_SingleInstance", out bool isNew);
            if (!isNew) { Shutdown(); return; }
            base.OnStartup(e);
            var w = new MainWindow();
            MainWindow = w;
            w.Show();
        }
    }
}
