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
            // Test modunda klasöre göre ayrı kilit: her test klasörü kendi kopyasını açabilsin
            string name = DevMode.On ? "Tessa_SingleInstance_Dev_" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(DevMode.Dir.ToLowerInvariant())))[..12] : "Tessa_SingleInstance";
            _mutex = new Mutex(true, name, out bool isNew);
            if (!isNew)
            {
                // Zaten açık: açık olana "öne gel" de, bu kopya kapansın
                try { using var ev = EventWaitHandle.OpenExisting(name + "_Show"); ev.Set(); } catch { }
                Shutdown();
                return;
            }
            base.OnStartup(e);
            // Önceki oturum PDF -> Word sırasında kapandıysa Word'ün uyarı ayarını eski hâline getir (sadece dosya varlığına bakar)
            OfficePdf.RestorePendingPdfWarning();
            // Önceki oturumlardan kalan geçici dönüşüm dosyaları: açılışı bekletmeden arka planda
            Task.Run(async () => { await Task.Delay(15000); Converter.CleanTemp(); });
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
            Converter.Shutdown(); // süren dönüşüm varsa iptal edilip kodlayıcının kapanması beklenir
            base.OnExit(e);
            if (Converter.Used)
            {
                // Dönüştürücü GPU sürücüsünü yükledi: normal çıkışta sürücü takılıyor (bkz. Converter.Used).
                // Ayarlar ve dosyalar zaten kaydedildi; süreci DLL kapanış kodu çalışmadan bitir.
                try { _mutex?.ReleaseMutex(); } catch { }
                TerminateProcess(GetCurrentProcess(), (uint)e.ApplicationExitCode);
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool TerminateProcess(IntPtr h, uint code);
    }
}
