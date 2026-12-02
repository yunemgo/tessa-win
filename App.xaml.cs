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
            string name = DevMode.On ? "Tessa_SingleInstance_Dev" : "Tessa_SingleInstance";
            _mutex = new Mutex(true, name, out bool isNew);
            if (!isNew)
            {
                // Zaten açık: açık olana "öne gel" de, bu kopya kapansın
                try { using var ev = EventWaitHandle.OpenExisting(name + "_Show"); ev.Set(); } catch { }
                Shutdown();
                return;
            }
            base.OnStartup(e);
            var w = new MainWindow();
            MainWindow = w;
            w.Show();
            ListenSecondLaunch(name + "_Show", w);
            _tray = new Tray(w);
            if (!DevMode.On) Shortcut.Ensure();
            Tessa.Startup.Repair();
        }

        /// <summary>İkinci açılış denemesinin sinyalini bekler (arka plan thread'i, uygulama kapanınca biter).</summary>
        static void ListenSecondLaunch(string evName, MainWindow w)
        {
            EventWaitHandle ev;
            try { ev = new EventWaitHandle(false, EventResetMode.AutoReset, evName); }
            catch { return; }
            new Thread(() =>
            {
                while (ev.WaitOne())
                    w.Dispatcher.BeginInvoke(new Action(w.OnSecondLaunch));
            }) { IsBackground = true, Name = "TessaSecondLaunch" }.Start();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _tray?.Dispose();
            base.OnExit(e);
        }
    }
}
