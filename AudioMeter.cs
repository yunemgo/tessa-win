using System.Runtime.InteropServices;

namespace Tessa
{
    /// <summary>
    /// Windows'un hazır ses seviyesi ölçerini (IAudioMeterInformation) okur.
    /// Ses yakalamaz, FFT yapmaz; bu yüzden CPU/RAM maliyeti neredeyse sıfır.
    /// </summary>
    public sealed class AudioMeter
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                         [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            int GetPeakValue(out float peak);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr notify);
            int UnregisterControlChangeNotify(IntPtr notify);
            int GetChannelCount(out uint count);
            int SetMasterVolumeLevel(float levelDb, ref Guid ctx);
            int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            int GetMasterVolumeLevel(out float levelDb);
            int GetMasterVolumeLevelScalar(out float level);
            int SetChannelVolumeLevel(uint ch, float levelDb, ref Guid ctx);
            int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            int GetChannelVolumeLevel(uint ch, out float levelDb);
            int GetChannelVolumeLevelScalar(uint ch, out float level);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        IAudioMeterInformation _meter;
        IAudioEndpointVolume _vol;
        Guid _ctx = Guid.Empty;
        DateTime _lastAcquire = DateTime.MinValue;

        void Acquire()
        {
            _lastAcquire = DateTime.Now;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out var dev) != 0 || dev == null)
                { _meter = null; return; }
                var iid = typeof(IAudioMeterInformation).GUID;
                dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var o);
                _meter = o as IAudioMeterInformation;
                var iid2 = typeof(IAudioEndpointVolume).GUID;
                dev.Activate(ref iid2, 23, IntPtr.Zero, out var o2);
                _vol = o2 as IAudioEndpointVolume;
            }
            catch { _meter = null; _vol = null; }
        }

        /// <summary>0..1 arası anlık tepe değeri.</summary>
        public float Peak()
        {
            // Kulaklık takılırsa vb. varsayılan cihaz değişebilir: 3 sn'de bir yenile
            if (_meter == null || (DateTime.Now - _lastAcquire).TotalSeconds > 3) Acquire();
            try
            {
                if (_meter != null && _meter.GetPeakValue(out var p) == 0) return p;
            }
            catch { _meter = null; }
            return 0f;
        }

        IAudioEndpointVolume Vol()
        {
            if (_vol == null || (DateTime.Now - _lastAcquire).TotalSeconds > 3) Acquire();
            return _vol;
        }

        /// <summary>Ana ses seviyesi 0..1 (okunamazsa -1).</summary>
        public float GetVolume()
        {
            try { if (Vol() != null && _vol.GetMasterVolumeLevelScalar(out var v) == 0) return v; } catch { _vol = null; }
            return -1f;
        }

        public void SetVolume(float v)
        {
            try { Vol()?.SetMasterVolumeLevelScalar(Math.Clamp(v, 0f, 1f), ref _ctx); } catch { _vol = null; }
        }

        public bool GetMute()
        {
            try { if (Vol() != null && _vol.GetMute(out var m) == 0) return m; } catch { _vol = null; }
            return false;
        }

        public void SetMute(bool m)
        {
            try { Vol()?.SetMute(m, ref _ctx); } catch { _vol = null; }
        }
    }
}
