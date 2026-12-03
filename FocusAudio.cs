using System.Runtime.InteropServices;
using System.Threading;

namespace Tessa
{
    /// <summary>
    /// Odak sesleri: bipler, tik ve arka plan sesi (yağmur, beyaz, kahverengi gürültü). Hepsi programla üretilir;
    /// ses dosyası yok. winmm waveOut ile tek akış (44.1 kHz, mono, 16 bit), 4 x 50 ms tampon, ayrı iş parçacığı.
    /// Çalacak bir şey kalmayınca 2 sn sonra cihaz kapanır (sessizken ses kartını meşgul etmez).
    /// </summary>
    sealed class FocusAudio
    {
        const int Rate = 44100, BufSamples = 2205, BufCount = 4;

        readonly object _lock = new object();
        readonly List<Voice> _voices = new List<Voice>();
        string _bg = "Off";
        float _bgVol;          // hedef (0-1)
        float _bgCur;          // yumuşak geçiş
        Thread _thread;
        readonly Random _rnd = new Random();

        // Gürültü durumları
        float _brown, _lp1, _lp2, _rainMod, _rainModTarget;
        int _rainModLeft;
        readonly List<Drop> _drops = new List<Drop>();

        class Voice { public double F; public int Len, Pos; public float Amp; public bool Click; }
        class Drop { public int Len, Pos; public float Amp, Lp, Q; }

        /// <summary>Arka plan sesi ve seviyesi (0-100). type Off ya da vol 0 ise susar.</summary>
        public void SetBackground(string type, int vol)
        {
            lock (_lock)
            {
                _bg = type ?? "Off";
                _bgVol = _bg == "Off" ? 0 : Math.Clamp(vol, 0, 100) / 100f;
            }
            if (_bgVol > 0) EnsureRunning();
        }

        /// <summary>Kısa ton(lar). Ardışık tonlar arasında 40 ms boşluk.</summary>
        public void Beep(float amp, params (double freq, int ms)[] tones)
        {
            lock (_lock)
            {
                int start = 0;
                foreach (var (f, ms) in tones)
                {
                    int len = Rate * ms / 1000;
                    _voices.Add(new Voice { F = f, Len = len, Pos = -start, Amp = amp });
                    start += len + Rate * 40 / 1000;
                }
            }
            EnsureRunning();
        }

        /// <summary>Saat tiki gibi çok kısa, yumuşak tık.</summary>
        public void Tick()
        {
            lock (_lock) _voices.Add(new Voice { F = 1800, Len = Rate * 18 / 1000, Amp = 0.10f, Click = true });
            EnsureRunning();
        }

        void EnsureRunning()
        {
            lock (_lock)
            {
                if (_thread != null && _thread.IsAlive) return;
                _thread = new Thread(Run) { IsBackground = true, Name = "FocusAudio", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
            }
        }

        public void Stop()
        {
            lock (_lock) { _voices.Clear(); _bgVol = 0; } // arka plan yumuşakça susar, cihaz 2 sn sonra kapanır
        }

        // ---------------- Üretim ----------------
        void Fill(short[] buf)
        {
            lock (_lock)
            {
                for (int i = 0; i < buf.Length; i++)
                {
                    // Arka plan seviyesine yumuşak geçiş (~0.3 sn)
                    _bgCur += (_bgVol - _bgCur) * 0.00008f;
                    float s = 0;
                    if (_bgCur > 0.0005f) s += Background() * _bgCur;

                    for (int v = _voices.Count - 1; v >= 0; v--)
                    {
                        var x = _voices[v];
                        if (x.Pos >= 0)
                        {
                            double t = (double)x.Pos / Rate;
                            float env;
                            if (x.Click) env = (float)Math.Exp(-x.Pos / (Rate * 0.003));
                            else
                            {
                                int a = Rate * 6 / 1000; // 6 ms giriş/çıkış: tık sesi olmasın
                                env = Math.Min(1f, Math.Min((float)x.Pos / a, (float)(x.Len - x.Pos) / a));
                            }
                            s += (float)Math.Sin(2 * Math.PI * x.F * t) * env * x.Amp;
                        }
                        if (++x.Pos >= x.Len) _voices.RemoveAt(v);
                    }
                    buf[i] = (short)(Math.Clamp(s, -1f, 1f) * 32000);
                }
            }
        }

        float White() => (float)(_rnd.NextDouble() * 2 - 1);

        float Background()
        {
            switch (_bg)
            {
                case "White":
                    return White() * 0.35f;
                case "Brown":
                    _brown = (_brown + 0.02f * White()) / 1.02f;
                    return _brown * 3.2f;
                case "Rain":
                    return Rain();
                default:
                    return 0;
            }
        }

        /// <summary>Yağmur: alçak geçiren süzgeçten geçmiş, yavaş dalgalanan gürültü (uzak yağmur) + rastgele damlalar.</summary>
        float Rain()
        {
            float w = White();
            _lp1 += (w - _lp1) * 0.18f;
            _lp2 += (_lp1 - _lp2) * 0.35f;
            if (--_rainModLeft <= 0) { _rainModTarget = 0.75f + (float)_rnd.NextDouble() * 0.35f; _rainModLeft = Rate / 2; }
            _rainMod += (_rainModTarget - _rainMod) * 0.00002f;
            float s = _lp2 * 0.55f * _rainMod + (w - _lp1) * 0.04f;

            // Saniyede ~45 damla; her biri 8-30 ms süzülmüş gürültü patlaması
            if (_rnd.NextDouble() < 45.0 / Rate && _drops.Count < 24)
                _drops.Add(new Drop
                {
                    Len = Rate * _rnd.Next(8, 30) / 1000,
                    Amp = 0.05f + (float)_rnd.NextDouble() * 0.22f,
                    Q = 0.25f + (float)_rnd.NextDouble() * 0.5f,
                });
            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                var d = _drops[i];
                float env = (float)Math.Exp(-4.0 * d.Pos / d.Len);
                d.Lp += (White() - d.Lp) * d.Q;
                s += d.Lp * env * d.Amp;
                if (++d.Pos >= d.Len) _drops.RemoveAt(i);
            }
            return s;
        }

        // ---------------- waveOut ----------------
        void Run()
        {
            var ev = new AutoResetEvent(false);
            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1, nChannels = 1, nSamplesPerSec = Rate, wBitsPerSample = 16,
                nBlockAlign = 2, nAvgBytesPerSec = Rate * 2, cbSize = 0,
            };
            if (waveOutOpen(out var h, WAVE_MAPPER, ref fmt, ev.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT) != 0)
                return;

            int hdrSize = Marshal.SizeOf<WAVEHDR>();
            var hdrs = new IntPtr[BufCount];
            var data = new IntPtr[BufCount];
            var tmp = new short[BufSamples];
            DateTime silentSince = DateTime.MaxValue;
            try
            {
                for (int i = 0; i < BufCount; i++)
                {
                    data[i] = Marshal.AllocHGlobal(BufSamples * 2);
                    hdrs[i] = Marshal.AllocHGlobal(hdrSize);
                    var hd = new WAVEHDR { lpData = data[i], dwBufferLength = BufSamples * 2 };
                    Marshal.StructureToPtr(hd, hdrs[i], false);
                    waveOutPrepareHeader(h, hdrs[i], hdrSize);
                    Fill(tmp);
                    Marshal.Copy(tmp, 0, data[i], BufSamples);
                    waveOutWrite(h, hdrs[i], hdrSize);
                }

                while (true)
                {
                    ev.WaitOne(200);
                    bool idle;
                    lock (_lock) idle = _voices.Count == 0 && _bgVol <= 0 && _bgCur < 0.001f;
                    if (idle) { if (silentSince == DateTime.MaxValue) silentSince = DateTime.Now; }
                    else silentSince = DateTime.MaxValue;
                    if ((DateTime.Now - silentSince).TotalSeconds > 2) break;

                    for (int i = 0; i < BufCount; i++)
                    {
                        var hd = Marshal.PtrToStructure<WAVEHDR>(hdrs[i]);
                        if ((hd.dwFlags & WHDR_DONE) == 0) continue;
                        Fill(tmp);
                        Marshal.Copy(tmp, 0, data[i], BufSamples);
                        waveOutWrite(h, hdrs[i], hdrSize);
                    }
                }
            }
            finally
            {
                waveOutReset(h);
                for (int i = 0; i < BufCount; i++)
                {
                    if (hdrs[i] != IntPtr.Zero) { waveOutUnprepareHeader(h, hdrs[i], hdrSize); Marshal.FreeHGlobal(hdrs[i]); }
                    if (data[i] != IntPtr.Zero) Marshal.FreeHGlobal(data[i]);
                }
                waveOutClose(h);
                ev.Dispose();
                lock (_lock) { if (_thread == Thread.CurrentThread) _thread = null; }
            }
            // Kapanırken yeni ses geldiyse tekrar başla
            bool more;
            lock (_lock) more = _voices.Count > 0 || _bgVol > 0;
            if (more) EnsureRunning();
        }

        const int WAVE_MAPPER = -1, CALLBACK_EVENT = 0x50000, WHDR_DONE = 1;

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEFORMATEX
        {
            public short wFormatTag, nChannels;
            public int nSamplesPerSec, nAvgBytesPerSec;
            public short nBlockAlign, wBitsPerSample, cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR
        {
            public IntPtr lpData;
            public int dwBufferLength, dwBytesRecorded;
            public IntPtr dwUser;
            public int dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }

        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
    }
}
