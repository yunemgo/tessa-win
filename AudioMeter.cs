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
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                         [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore props);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey { public Guid fmtid; public uint pid; }

        [StructLayout(LayoutKind.Sequential)]
        struct PropVariant { public ushort vt; public ushort w1, w2, w3; public IntPtr p; public IntPtr p2; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pv);

        // Varsayılan ses çıkışını değiştirmek için Windows'un belgelenmemiş ama yaygın kullanılan arayüzü
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        class PolicyConfigClient { }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr format);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Bool)] bool def, IntPtr format);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Bool)] bool def, IntPtr defaultPeriod, IntPtr minimumPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr period);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Bool)] bool fx, IntPtr key, IntPtr value);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Bool)] bool fx, IntPtr key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string name, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Bool)] bool visible);
        }

        public class OutDev
        {
            public string Id, Name;
            public bool IsDefault;
        }

        /// <summary>Etkin ses çıkış cihazları (hoparlör, kulaklık...).</summary>
        public List<OutDev> OutputDevices()
        {
            var list = new List<OutDev>();
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                string defId = null;
                if (en.GetDefaultAudioEndpoint(0, 1, out var dd) == 0 && dd != null) dd.GetId(out defId);
                if (en.EnumAudioEndpoints(0 /*eRender*/, 1 /*DEVICE_STATE_ACTIVE*/, out var col) != 0 || col == null) return list;
                col.GetCount(out var n);
                for (uint i = 0; i < n; i++)
                {
                    if (col.Item(i, out var dev) != 0 || dev == null) continue;
                    if (dev.GetId(out var id) != 0 || id == null) continue;
                    string name = id;
                    if (dev.OpenPropertyStore(0 /*STGM_READ*/, out var ps) == 0 && ps != null)
                    {
                        var key = new PropertyKey { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 }; // PKEY_Device_FriendlyName
                        if (ps.GetValue(ref key, out var pv) == 0)
                        {
                            if (pv.vt == 31 /*VT_LPWSTR*/) name = Marshal.PtrToStringUni(pv.p) ?? id;
                            PropVariantClear(ref pv);
                        }
                    }
                    list.Add(new OutDev { Id = id, Name = name, IsDefault = id == defId });
                }
            }
            catch { }
            return list;
        }

        /// <summary>Seçilen cihazı varsayılan çıkış yapar (konsol, multimedya, iletişim).</summary>
        public bool SetDefault(string id)
        {
            try
            {
                var pc = (IPolicyConfig)new PolicyConfigClient();
                bool ok = true;
                for (int role = 0; role < 3; role++) ok &= pc.SetDefaultEndpoint(id, role) == 0;
                _lastAcquire = DateTime.MinValue; // ölçer ve ses yeni cihaza bağlansın
                _meter = null;
                _vol = null;
                return ok;
            }
            catch { return false; }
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
