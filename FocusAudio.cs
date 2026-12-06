using System.Runtime.InteropServices;
using System.Threading;

namespace Tessa
{
    /// <summary>
    /// Odak sesleri: bipler ve tik (programla üretilir) + kullanıcının kendi arka plan sesi (dosyadan, döngüde).
    /// winmm waveOut ile tek akış (44.1 kHz, stereo, 16 bit), 4 x 50 ms tampon, ayrı iş parçacığı.
    /// Arka plan dosyası sadece çalarken açıktır: susunca kaldığı yer kaydedilir ve dosya kapanır.
    /// Çalacak bir şey kalmayınca 2 sn sonra cihaz kapanır (sessizken ses kartını meşgul etmez).
    /// </summary>
    sealed class FocusAudio
    {
        const int Rate = SoundStream.Rate, BufFrames = 2205, BufCount = 4;
        const double FadeIn = 0.5, FadeOut = 0.3, VolGlide = 0.08;

        readonly object _lock = new object();
        readonly List<Voice> _voices = new List<Voice>();
        Thread _thread;

        // Arka plan sesi
        string _want;              // çalması istenen dosya (null = sessiz)
        float _vol;                // istenen genlik
        LoopPlayer _cur;           // sadece ses iş parçacığı kullanır
        LoopPlayer _ready;         // açıldı, devralınmayı bekliyor
        string _opening;
        string _savedPath; long _savedPos;
        bool _keep = true;
        float _gain, _target, _step;
        readonly float[] _bg = new float[BufFrames * 2];

        /// <summary>Arka plan dosyası açılamadı ya da okunurken bozuk çıktı (herhangi bir iş parçacığından gelir).</summary>
        public event Action<string> Failed;

        class Voice { public double F; public int Len, Pos; public float Amp; public bool Click; }

        /// <summary>Bu dosyayı döngüde çal. Aynı dosya daha önce duraklatıldıysa kaldığı yerden sürer;
        /// başka bir ses çalıyorsa o yumuşakça susar, sonra bu başlar.</summary>
        public void Play(string path, int vol)
        {
            bool open = false;
            lock (_lock)
            {
                _want = path;
                _keep = true;
                _vol = Amp(vol);
                if (path != null && _cur?.Path != path && _ready?.Path != path && _opening != path) { _opening = path; open = true; }
            }
            if (open)
            {
                long resume;
                lock (_lock) resume = _savedPath == path ? _savedPos : 0;
                Task.Run(() =>
                {
                    LoopPlayer p = null;
                    try { p = LoopPlayer.Open(path, resume); DevMode.Log($"bg open {System.IO.Path.GetFileName(path)} from {resume}"); }
                    catch
                    {
                        lock (_lock) { if (_opening == path) _opening = null; if (_want == path) _want = null; if (_savedPath == path) _savedPath = null; }
                        DevMode.Log($"bg failed {System.IO.Path.GetFileName(path)}");
                        Failed?.Invoke(path);
                        return;
                    }
                    lock (_lock)
                    {
                        if (_opening == path) _opening = null;
                        if (_want == path && _ready == null) { _ready = p; p = null; }
                    }
                    p?.Dispose();
                    EnsureRunning();
                });
            }
            EnsureRunning();
        }

        /// <summary>Arka plan sesini yumuşakça sustur. keep: yeri kaydedilir (Play ile aynı dosya kaldığı yerden sürer);
        /// false: unutulur, bir dahaki sefere baştan başlar.</summary>
        public void Pause(bool keep = true) { lock (_lock) { _want = null; _keep = keep; if (!keep) _savedPath = null; } }

        public void SetVolume(int vol) { lock (_lock) _vol = Amp(vol); }

        static float Amp(int vol) { float v = Math.Clamp(vol, 0, 100) / 100f; return v * v; }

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
            lock (_lock) { _voices.Clear(); _want = null; } // arka plan yumuşakça susar, cihaz 2 sn sonra kapanır
        }

        // ---------------- Üretim ----------------
        void Fill(short[] buf)
        {
            LoopPlayer cur;
            lock (_lock)
            {
                if (_ready != null && _ready.Path != _want) { _ready.Dispose(); _ready = null; }
                if (_cur == null && _ready != null) { _cur = _ready; _ready = null; _gain = 0; _target = 0; }
                float want = _cur != null && _cur.Path == _want ? _vol : 0;
                if (want != _target)
                {
                    double dur = want == 0 ? FadeOut : _gain < 0.001f ? FadeIn : VolGlide;
                    _step = (float)(Math.Abs(want - _gain) / (dur * Rate));
                    _target = want;
                }
                cur = _cur;
            }

            bool bgOk = false;
            if (cur != null)
            {
                try { cur.Read(_bg, BufFrames); bgOk = true; }
                catch
                {
                    lock (_lock) { _cur = null; if (_want == cur.Path) _want = null; if (_savedPath == cur.Path) _savedPath = null; }
                    DevMode.Log($"bg read failed {System.IO.Path.GetFileName(cur.Path)}");
                    cur.Dispose();
                    Failed?.Invoke(cur.Path);
                    cur = null;
                }
            }

            lock (_lock)
            {
                for (int i = 0; i < BufFrames; i++)
                {
                    float l = 0, r = 0;
                    if (bgOk)
                    {
                        if (_gain < _target) _gain = Math.Min(_target, _gain + _step);
                        else if (_gain > _target) _gain = Math.Max(_target, _gain - _step);
                        l = _bg[i * 2] * _gain; r = _bg[i * 2 + 1] * _gain;
                    }

                    float s = 0;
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
                    buf[i * 2] = (short)(Math.Clamp(l + s, -1f, 1f) * 32000);
                    buf[i * 2 + 1] = (short)(Math.Clamp(r + s, -1f, 1f) * 32000);
                }

                // Sustu: yeri kaydet, dosyayı kapat (sadece çalarken açık)
                if (cur != null && _cur == cur && _target == 0 && _gain <= 0 && _want != cur.Path)
                {
                    if (_keep) { _savedPath = cur.Path; _savedPos = cur.Position; } else _savedPath = null;
                    DevMode.Log($"bg close {System.IO.Path.GetFileName(cur.Path)} at {cur.Position} keep {_keep}");
                    _cur = null;
                }
                else cur = null;
            }
            cur?.Dispose();
        }

        // ---------------- waveOut ----------------
        void Run()
        {
            var ev = new AutoResetEvent(false);
            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1, nChannels = 2, nSamplesPerSec = Rate, wBitsPerSample = 16,
                nBlockAlign = 4, nAvgBytesPerSec = Rate * 4, cbSize = 0,
            };
            if (waveOutOpen(out var h, WAVE_MAPPER, ref fmt, ev.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT) != 0)
                return;

            const int bytes = BufFrames * 4;
            int hdrSize = Marshal.SizeOf<WAVEHDR>();
            var hdrs = new IntPtr[BufCount];
            var data = new IntPtr[BufCount];
            var tmp = new short[BufFrames * 2];
            DateTime silentSince = DateTime.MaxValue;
            try
            {
                for (int i = 0; i < BufCount; i++)
                {
                    data[i] = Marshal.AllocHGlobal(bytes);
                    hdrs[i] = Marshal.AllocHGlobal(hdrSize);
                    var hd = new WAVEHDR { lpData = data[i], dwBufferLength = bytes };
                    Marshal.StructureToPtr(hd, hdrs[i], false);
                    waveOutPrepareHeader(h, hdrs[i], hdrSize);
                    Fill(tmp);
                    Marshal.Copy(tmp, 0, data[i], tmp.Length);
                    waveOutWrite(h, hdrs[i], hdrSize);
                }

                while (true)
                {
                    ev.WaitOne(200);
                    bool idle;
                    lock (_lock) idle = _voices.Count == 0 && _cur == null && _ready == null && _opening == null;
                    if (idle) { if (silentSince == DateTime.MaxValue) silentSince = DateTime.Now; }
                    else silentSince = DateTime.MaxValue;
                    if ((DateTime.Now - silentSince).TotalSeconds > 2) break;

                    for (int i = 0; i < BufCount; i++)
                    {
                        var hd = Marshal.PtrToStructure<WAVEHDR>(hdrs[i]);
                        if ((hd.dwFlags & WHDR_DONE) == 0) continue;
                        Fill(tmp);
                        Marshal.Copy(tmp, 0, data[i], tmp.Length);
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
            lock (_lock) more = _voices.Count > 0 || _ready != null || _cur != null;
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
