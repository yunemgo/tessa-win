using System.IO;
using System.Runtime.InteropServices;

namespace Tessa
{
    /// <summary>
    /// Ses dosyasını Windows Media Foundation ile akış halinde çözer (mp3, m4a/aac, wav, wma, flac, ogg ve Windows'un
    /// açabildiği her şey). Çıktı her zaman 44.1 kHz, stereo, float: dönüştürmeyi Source Reader yapar. Dosya belleğe
    /// tamamen yüklenmez, her okumada birkaç on ms'lik parça gelir. Nesneler serbest iş parçacıklı: açan ve okuyan
    /// iş parçacığı farklı olabilir (aynı anda iki iş parçacığı okumamalı).
    /// </summary>
    sealed unsafe class SoundStream : IDisposable
    {
        public const int Rate = 44100;
        IntPtr _reader;
        long _discardUntil = -1;   // SeekExact: bu kareden önceki çıktı atılır
        long _nextFrame;           // sıradaki kare (zaman damgasından)

        /// <summary>Dosya süresi (kare). Bilinmiyorsa 0.</summary>
        public long DurationFrames { get; private set; }

        SoundStream() { }

        public static SoundStream Open(string path)
        {
            Mf.Start();
            var s = new SoundStream();
            try
            {
                Mf.Check(Mf.MFCreateSourceReaderFromURL(path, IntPtr.Zero, out s._reader));
                // Sadece ilk ses akışı
                Mf.Check(Vt.Call(s._reader, 4, Mf.ALL_STREAMS, 0));          // SetStreamSelection(all, false)
                Mf.Check(Vt.Call(s._reader, 4, Mf.FIRST_AUDIO, 1));          // SetStreamSelection(audio, true)

                Mf.Check(Mf.MFCreateMediaType(out var mt));
                try
                {
                    var major = Mf.MT_MAJOR_TYPE; var audio = Mf.MediaType_Audio;
                    var sub = Mf.MT_SUBTYPE; var flt = Mf.AudioFormat_Float;
                    Mf.Check(Vt.SetGuid(mt, &major, &audio));
                    Mf.Check(Vt.SetGuid(mt, &sub, &flt));
                    var ch = Mf.MT_AUDIO_NUM_CHANNELS; Mf.Check(Vt.SetU32(mt, &ch, 2));
                    var sr = Mf.MT_AUDIO_SAMPLES_PER_SECOND; Mf.Check(Vt.SetU32(mt, &sr, Rate));
                    var bps = Mf.MT_AUDIO_BITS_PER_SAMPLE; Mf.Check(Vt.SetU32(mt, &bps, 32));
                    var ba = Mf.MT_AUDIO_BLOCK_ALIGNMENT; Mf.Check(Vt.SetU32(mt, &ba, 8));
                    var ab = Mf.MT_AUDIO_AVG_BYTES_PER_SECOND; Mf.Check(Vt.SetU32(mt, &ab, Rate * 8));
                    var ind = Mf.MT_ALL_SAMPLES_INDEPENDENT; Mf.Check(Vt.SetU32(mt, &ind, 1));
                    // SetCurrentMediaType(audio, NULL, mt): kod çözücü + yeniden örnekleyici + kanal dönüştürücü eklenir
                    Mf.Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Vt.Fn(s._reader, 7))(s._reader, Mf.FIRST_AUDIO, IntPtr.Zero, mt));
                }
                finally { Marshal.Release(mt); }

                // Süre: GetPresentationAttribute(MEDIASOURCE, MF_PD_DURATION)
                var pv = stackalloc byte[24];
                new Span<byte>(pv, 24).Clear();
                var dur = Mf.PD_DURATION;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, byte*, int>)Vt.Fn(s._reader, 12))(s._reader, Mf.MEDIASOURCE, &dur, pv) >= 0
                    && *(ushort*)pv == 21 /* VT_UI8 */)
                    s.DurationFrames = (long)(*(ulong*)(pv + 8) * (double)Rate / 1e7);
                return s;
            }
            catch { s.Dispose(); throw; }
        }

        /// <summary>Dosyada bu kareye git. Bir miktar önceye atlar, fazlasını zaman damgasına bakarak atar
        /// (MP3'te konumlanma kare hassasiyetinde değil).</summary>
        public void SeekExact(long frame)
        {
            long from = Math.Max(0, frame - Rate / 2);
            var pv = stackalloc byte[24];
            new Span<byte>(pv, 24).Clear();
            *(ushort*)pv = 20; // VT_I8
            *(long*)(pv + 8) = frame <= 0 ? 0 : (long)(from * 1e7 / Rate);
            var none = Guid.Empty;
            Mf.Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, byte*, int>)Vt.Fn(_reader, 8))(_reader, &none, pv));
            _discardUntil = frame;
            _nextFrame = frame <= 0 ? 0 : from;
        }

        /// <summary>Bir parça çözer ve sona ekler. Dosya bittiyse false.</summary>
        public bool ReadChunk(FrameRing into)
        {
            while (true)
            {
                uint idx, flags; long ts; IntPtr sample;
                Mf.Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Vt.Fn(_reader, 9))
                    (_reader, Mf.FIRST_AUDIO, 0, &idx, &flags, &ts, &sample));
                if ((flags & 1) != 0) throw new IOException("Okuma hatası");
                if (sample == IntPtr.Zero)
                {
                    if ((flags & 2) != 0) return false; // ENDOFSTREAM
                    continue;                            // boşluk / akış olayı
                }
                try
                {
                    IntPtr buf;
                    Mf.Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vt.Fn(sample, 41))(sample, &buf)); // ConvertToContiguousBuffer
                    try
                    {
                        byte* p; uint max, len;
                        Mf.Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Vt.Fn(buf, 3))(buf, &p, &max, &len));
                        try
                        {
                            int frames = (int)(len / 8);
                            long first = ts > 0 ? (long)Math.Round(ts * (double)Rate / 1e7) : _nextFrame;
                            int skip = 0;
                            if (_discardUntil >= 0)
                            {
                                skip = (int)Math.Clamp(_discardUntil - first, 0, frames);
                                if (first + frames > _discardUntil) _discardUntil = -1;
                            }
                            if (frames > skip) into.Write((float*)p + skip * 2, frames - skip);
                            _nextFrame = first + frames;
                        }
                        finally { Vt.Call(buf, 4); } // Unlock
                    }
                    finally { Marshal.Release(buf); }
                }
                finally { Marshal.Release(sample); }
                if (into.Count > 0 || (flags & 2) != 0) return (flags & 2) == 0;
            }
        }

        public void Dispose()
        {
            if (_reader != IntPtr.Zero) { Marshal.Release(_reader); _reader = IntPtr.Zero; }
        }
    }

    /// <summary>Stereo float halka tampon (kare = 2 float).</summary>
    sealed unsafe class FrameRing
    {
        float[] _d;
        int _head, _count; // kare cinsinden
        public FrameRing(int frames) { _d = new float[frames * 2]; }
        public int Count => _count;
        int Cap => _d.Length / 2;

        public void Write(float* src, int frames)
        {
            if (_count + frames > Cap)
            {
                var n = new float[Math.Max(Cap * 2, _count + frames) * 2];
                for (int i = 0; i < _count; i++) { var (l, r) = Peek(i); n[i * 2] = l; n[i * 2 + 1] = r; }
                _d = n; _head = 0;
            }
            int cap = Cap;
            for (int i = 0; i < frames; i++)
            {
                int k = ((_head + _count + i) % cap) * 2;
                _d[k] = src[i * 2]; _d[k + 1] = src[i * 2 + 1];
            }
            _count += frames;
        }

        public (float l, float r) Peek(int i)
        {
            int k = ((_head + i) % Cap) * 2;
            return (_d[k], _d[k + 1]);
        }

        public (float l, float r) Pop()
        {
            var v = Peek(0);
            _head = (_head + 1) % Cap; _count--;
            return v;
        }

        /// <summary>Sondan kare sil.</summary>
        public void TrimEnd(int frames) => _count = Math.Max(0, _count - frames);
        public void Clear() { _head = 0; _count = 0; }
    }

    /// <summary>
    /// Bir ses dosyasını boşluksuz döngüde çalar. Baştaki ve sondaki dijital sessizlik atılır (MP3 doldurması
    /// geçişte boşluk olarak duyulur). Dosyanın son 0,5 sn'si ilk 0,5 sn'siyle üst üste bindirilir (eşit güçte
    /// crossfade): geçişte ne boşluk ne tık olur. Baş kısım (0,5 sn) bellekte tutulur, kalan akış halinde okunur.
    /// </summary>
    sealed class LoopPlayer : IDisposable
    {
        const float Silence = 0.0002f;              // ~ -74 dB
        const int MaxLeadScan = SoundStream.Rate * 10;
        readonly SoundStream _src;
        readonly float[] _head;                     // _start'tan itibaren F kare
        readonly int _f;                            // crossfade uzunluğu (kare)
        readonly long _start;                       // baştaki sessizlikten sonraki ilk kare
        readonly int _look;                         // sondaki sessizliği bulmak için ileri okuma
        readonly FrameRing _ring = new FrameRing(SoundStream.Rate * 3);
        bool _eof, _ending;
        int _crossLen, _xPos, _xLeft;

        /// <summary>Sıradaki çıkacak karenin dosyadaki yeri (duraklatıp sonra devam etmek için).</summary>
        public long Position { get; private set; }
        public string Path { get; }

        LoopPlayer(string path, SoundStream src, float[] head, int f, long start)
        {
            Path = path; _src = src; _head = head; _f = f; _start = start;
            _look = f + SoundStream.Rate; // F + 1 sn
        }

        /// <summary>Dosyayı açar, baş kısmı hazırlar ve resume karesinden (0 = baştan) çalmaya hazırlanır.
        /// Açılamazsa ya da ses yoksa istisna atar.</summary>
        public static LoopPlayer Open(string path, long resume = 0)
        {
            var src = SoundStream.Open(path);
            try
            {
                var ring = new FrameRing(SoundStream.Rate);
                long pos = 0, start = -1;
                bool eof = false;
                // Baştaki sessizliği atla
                while (start < 0 && !eof && pos < MaxLeadScan)
                {
                    ring.Clear();
                    eof = !src.ReadChunk(ring);
                    for (int i = 0; i < ring.Count; i++)
                    {
                        var (l, r) = ring.Peek(i);
                        if (Math.Abs(l) > Silence || Math.Abs(r) > Silence) { start = pos + i; break; }
                    }
                    if (start < 0) pos += ring.Count;
                }
                if (start < 0)
                {
                    if (pos == 0) throw new InvalidDataException("Ses yok");
                    start = 0; // tamamen sessiz ya da çok uzun sessizlik: baştan çal
                    src.SeekExact(0); ring.Clear(); pos = 0; eof = false;
                }

                long dur = src.DurationFrames > 0 ? src.DurationFrames - start : long.MaxValue;
                int f = (int)Math.Clamp(dur / 3, SoundStream.Rate / 50, SoundStream.Rate / 2);

                // Baş kısım: ring'de start'tan itibaren olanlar + gerekirse devamı
                var head = new float[f * 2];
                int have = 0;
                int skip = (int)(start - pos);
                for (int i = skip; i < ring.Count && have < f; i++, have++) { var (l, r) = ring.Peek(i); head[have * 2] = l; head[have * 2 + 1] = r; }
                while (have < f && !eof)
                {
                    ring.Clear();
                    eof = !src.ReadChunk(ring);
                    for (int i = 0; i < ring.Count && have < f; i++, have++) { var (l, r) = ring.Peek(i); head[have * 2] = l; head[have * 2 + 1] = r; }
                }
                if (have < f) { f = Math.Max(1, have / 3); }

                var p = new LoopPlayer(path, src, head, f, start);
                long at = resume > start ? resume : start;
                if (src.DurationFrames > 0 && at >= src.DurationFrames - f) at = start;
                src.SeekExact(at);
                p.Position = at;
                return p;
            }
            catch { src.Dispose(); throw; }
        }

        /// <summary>Stereo kareleri doldurur (dst uzunluğu = frames * 2). Hata olursa istisna atar.</summary>
        public void Read(float[] dst, int frames)
        {
            int n = 0;
            while (n < frames)
            {
                if (_xLeft > 0)
                {
                    // Eşit güçte crossfade: kuyruk (ring başında) azalır, baş artar
                    var (tl, tr) = _ring.Pop();
                    double t = (_xPos + 0.5) / _crossLen;
                    float gOut = (float)Math.Cos(t * Math.PI / 2), gIn = (float)Math.Sin(t * Math.PI / 2);
                    dst[n * 2] = tl * gOut + _head[_xPos * 2] * gIn;
                    dst[n * 2 + 1] = tr * gOut + _head[_xPos * 2 + 1] * gIn;
                    _xPos++; _xLeft--; n++;
                    Position = _start + _xPos;
                    continue;
                }
                if (!_eof && _ring.Count < _look + (frames - n))
                {
                    if (!_src.ReadChunk(_ring)) _eof = true;
                    continue;
                }
                if (!_eof)
                {
                    int k = Math.Min(_ring.Count - _look, frames - n);
                    Copy(dst, ref n, k);
                    continue;
                }
                if (!_ending)
                {
                    // Dosya bitti: sondaki sessizliği at, kuyruk uzunluğunu belirle
                    int trail = 0;
                    for (int i = _ring.Count - 1; i >= 0; i--)
                    {
                        var (l, r) = _ring.Peek(i);
                        if (Math.Abs(l) > Silence || Math.Abs(r) > Silence) break;
                        trail++;
                    }
                    _ring.TrimEnd(trail);
                    _crossLen = Math.Min(_f, _ring.Count);
                    _ending = true;
                }
                int normal = _ring.Count - _crossLen;
                if (normal > 0) { Copy(dst, ref n, Math.Min(normal, frames - n)); continue; }
                if (_crossLen <= 0)
                {
                    // Kuyruk yok (çok kısa dosya): doğrudan baştan
                    _src.SeekExact(_start); _eof = false; _ending = false;
                    Position = _start;
                    continue;
                }
                // Kuyruk ring'de duruyor; dosya baştan + crossLen'den devam eder, yeni veri kuyruğun arkasına eklenir
                _xPos = 0; _xLeft = _crossLen;
                _src.SeekExact(_start + _crossLen);
                _eof = false; _ending = false;
            }
        }

        void Copy(float[] dst, ref int n, int k)
        {
            for (int i = 0; i < k; i++, n++)
            {
                var (l, r) = _ring.Pop();
                dst[n * 2] = l; dst[n * 2 + 1] = r;
            }
            Position += k;
        }

        public void Dispose() => _src.Dispose();
    }

    /// <summary>COM vtable çağrıları (tanım yazmadan, indeksle).</summary>
    static unsafe class Vt
    {
        public static IntPtr Fn(IntPtr obj, int i) => (*(IntPtr**)obj)[i];
        public static int Call(IntPtr obj, int i) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(obj, i))(obj);
        public static int Call(IntPtr obj, int i, uint a, int b) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)Fn(obj, i))(obj, a, b);
        // IMFAttributes::SetUINT32 = 21, SetGUID = 24
        public static int SetU32(IntPtr obj, Guid* key, int v) => ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, int, int>)Fn(obj, 21))(obj, key, v);
        public static int SetGuid(IntPtr obj, Guid* key, Guid* v) => ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Fn(obj, 24))(obj, key, v);
    }

    static class Mf
    {
        static readonly object _lock = new object();
        static bool _started;

        public static void Start()
        {
            lock (_lock)
            {
                if (_started) return;
                Check(MFStartup(0x00020070, 1 /* MFSTARTUP_LITE: soket yok, sadece dosya */));
                _started = true;
            }
        }

        public static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        public const uint ALL_STREAMS = 0xFFFFFFFE, FIRST_AUDIO = 0xFFFFFFFD, MEDIASOURCE = 0xFFFFFFFF;
        public static readonly Guid MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        public static readonly Guid MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static readonly Guid MediaType_Audio = new Guid("73647561-0000-0010-8000-00AA00389B71");
        public static readonly Guid AudioFormat_Float = new Guid("00000003-0000-0010-8000-00AA00389B71");
        public static readonly Guid MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        public static readonly Guid MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        public static readonly Guid MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        public static readonly Guid MT_AUDIO_BLOCK_ALIGNMENT = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        public static readonly Guid MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        public static readonly Guid MT_ALL_SAMPLES_INDEPENDENT = new Guid("c9173739-5e56-461c-b713-46fb995cb95f");
        public static readonly Guid PD_DURATION = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IntPtr mt);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSourceReaderFromURL(string url, IntPtr attrs, out IntPtr reader);
    }
}
