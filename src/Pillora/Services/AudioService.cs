using System.Runtime.InteropServices;

namespace Pillora.Services;

public sealed class AudioOutputDevice
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsDefault { get; init; }
}

/// <summary>
/// Event-driven Windows CoreAudio COM integration:
/// - Real-time master volume & mute callback (zero polling!)
/// - One-click default output switching via IPolicyConfig
/// </summary>
public sealed class AudioService : IDisposable
{
    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _defaultDevice;
    private IAudioEndpointVolume? _endpointVolume;
    private IAudioMeterInformation? _meterInfo;
    private VolumeCallback? _callback;

    public int VolumePercent { get; private set; } = 50;
    public bool IsMuted { get; private set; }
    public string DefaultDeviceName { get; private set; } = "Speakers";

    public event Action<int, bool, bool>? VolumeChanged; // (percent, muted, fromExternal)

    public void Initialize()
    {
        try
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            AttachDefaultEndpoint();
        }
        catch
        {
            // Audio service unavailable
        }
    }

    private void AttachDefaultEndpoint()
    {
        if (_enumerator is null) return;
        DetachEndpoint();

        try
        {
            _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out _defaultDevice);
            if (_defaultDevice is null) return;

            DefaultDeviceName = GetDeviceFriendlyName(_defaultDevice);

            var iid = typeof(IAudioEndpointVolume).GUID;
            _defaultDevice.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var volObj);
            _endpointVolume = (IAudioEndpointVolume)volObj;

            _endpointVolume.GetMasterVolumeLevelScalar(out var scalar);
            _endpointVolume.GetMute(out var muted);
            VolumePercent = (int)Math.Round(scalar * 100.0);
            IsMuted = muted;

            _callback = new VolumeCallback(this);
            _endpointVolume.RegisterControlChangeNotify(_callback);

            // Real-time stereo peak meter for Sound-Sync Edge Lighting (zero mic/loopback permission!)
            try
            {
                var meterIid = typeof(IAudioMeterInformation).GUID;
                _defaultDevice.Activate(ref meterIid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var meterObj);
                _meterInfo = (IAudioMeterInformation)meterObj;
            }
            catch
            {
                _meterInfo = null;
            }
        }
        catch
        {
            // No active output device
        }
    }

    public void TryGetStereoPeaks(out float left, out float right)
    {
        left = 0f;
        right = 0f;
        if (_meterInfo is null) return;

        try
        {
            _meterInfo.GetMeteringChannelCount(out uint count);
            if (count >= 2)
            {
                var peaks = new float[count];
                _meterInfo.GetChannelsPeakValues(count, peaks);
                left = Math.Clamp(peaks[0], 0f, 1f);
                right = Math.Clamp(peaks[1], 0f, 1f);
                return;
            }
            _meterInfo.GetPeakValue(out float mono);
            left = right = Math.Clamp(mono, 0f, 1f);
        }
        catch
        {
            left = right = 0f;
        }
    }

    private void DetachEndpoint()
    {
        if (_endpointVolume is not null && _callback is not null)
        {
            try { _endpointVolume.UnregisterControlChangeNotify(_callback); } catch { }
        }
        _callback = null;
        if (_endpointVolume is not null)
        {
            try { Marshal.ReleaseComObject(_endpointVolume); } catch { }
            _endpointVolume = null;
        }
        if (_meterInfo is not null)
        {
            try { Marshal.ReleaseComObject(_meterInfo); } catch { }
            _meterInfo = null;
        }
        if (_defaultDevice is not null)
        {
            try { Marshal.ReleaseComObject(_defaultDevice); } catch { }
            _defaultDevice = null;
        }
    }

    public void SetVolume(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        try
        {
            _endpointVolume?.SetMasterVolumeLevelScalar(percent / 100.0f, Guid.Empty);
            VolumePercent = percent;
        }
        catch { }
    }

    public void ToggleMute()
    {
        try
        {
            bool next = !IsMuted;
            _endpointVolume?.SetMute(next, Guid.Empty);
            IsMuted = next;
        }
        catch { }
    }

    public List<AudioOutputDevice> GetOutputDevices()
    {
        var list = new List<AudioOutputDevice>();
        if (_enumerator is null) return list;

        try
        {
            string? defaultId = null;
            if (_meterInfo is not null)
        {
            try { Marshal.ReleaseComObject(_meterInfo); } catch { }
            _meterInfo = null;
        }
        if (_defaultDevice is not null)
            {
                _defaultDevice.GetId(out defaultId);
            }

            _enumerator.EnumAudioEndpoints(EDataFlow.eRender, 1 /*DEVICE_STATE_ACTIVE*/, out var collection);
            collection.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                collection.Item(i, out var dev);
                dev.GetId(out var id);
                var name = GetDeviceFriendlyName(dev);
                list.Add(new AudioOutputDevice
                {
                    Id = id,
                    Name = name,
                    IsDefault = id == defaultId
                });
                Marshal.ReleaseComObject(dev);
            }
            Marshal.ReleaseComObject(collection);
        }
        catch { }

        return list;
    }

    public bool SetDefaultOutputDevice(string deviceId)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            policy.SetDefaultEndpoint(deviceId, ERole.eConsole);
            policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            policy.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            Marshal.ReleaseComObject(policy);
            AttachDefaultEndpoint();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void OnExternalNotify(float levelScalar, bool muted)
    {
        int pct = (int)Math.Round(levelScalar * 100.0);
        if (pct == VolumePercent && muted == IsMuted) return;
        VolumePercent = pct;
        IsMuted = muted;
        VolumeChanged?.Invoke(pct, muted, true);
    }

    private static string GetDeviceFriendlyName(IMMDevice device)
    {
        try
        {
            device.OpenPropertyStore(0 /*STGM_READ*/, out var store);
            var key = new PROPERTYKEY
            {
                fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
                pid = 14 // PKEY_Device_FriendlyName
            };
            store.GetValue(ref key, out var pv);
            var name = Marshal.PtrToStringUni(pv.pwszVal) ?? "Audio Output";
            PropVariantClear(ref pv);
            Marshal.ReleaseComObject(store);
            // Shorten noisy suffix slightly
            var paren = name.IndexOf(" (", StringComparison.Ordinal);
            return paren > 4 ? name[..paren] : name;
        }
        catch
        {
            return "Audio Output";
        }
    }

    public void Dispose()
    {
        DetachEndpoint();
        if (_enumerator is not null)
        {
            try { Marshal.ReleaseComObject(_enumerator); } catch { }
            _enumerator = null;
        }
    }

    private sealed class VolumeCallback : IAudioEndpointVolumeCallback
    {
        private readonly AudioService _owner;
        public VolumeCallback(AudioService owner) => _owner = owner;

        public int OnNotify(IntPtr pNotifyData)
        {
            var data = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(pNotifyData);
            _owner.OnExternalNotify(data.fMasterVolume, data.bMuted != 0);
            return 0;
        }
    }

    // ===== COM Declarations =====
    private enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
    private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr pwszVal;
        public IntPtr pad;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIO_VOLUME_NOTIFICATION_DATA
    {
        public Guid guidEventContext;
        public int bMuted;
        public float fMasterVolume;
        public uint nChannels;
        public float afChannelVolumes;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        int GetCount(out uint pcDevices);
        int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint cProps);
        int GetAt(uint iProp, out PROPERTYKEY pkey);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig]
        int OnNotify(IntPtr pNotifyData);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        int GetMixFormat(string pwstrDeviceId, IntPtr ppFormat);
        int GetDeviceFormat(string pwstrDeviceId, int bDefault, IntPtr ppFormat);
        int ResetDeviceFormat(string pwstrDeviceId);
        int SetDeviceFormat(string pwstrDeviceId, IntPtr pEndpointFormat, IntPtr pMixFormat);
        int GetProcessingPeriod(string pwstrDeviceId, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        int SetProcessingPeriod(string pwstrDeviceId, IntPtr pmftPeriod);
        int GetShareMode(string pwstrDeviceId, IntPtr pMode);
        int SetShareMode(string pwstrDeviceId, IntPtr mode);
        int GetPropertyValue(string pwstrDeviceId, int bFxStore, IntPtr key, IntPtr pv);
        int SetPropertyValue(string pwstrDeviceId, int bFxStore, IntPtr key, IntPtr pv);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, ERole role);
        int SetEndpointVisibility(string pwstrDeviceId, int bVisible);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        int GetPeakValue(out float pfPeak);
        int GetMeteringChannelCount(out uint pnChannelCount);
        int GetChannelsPeakValues(uint u32ChannelCount, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] afPeakValues);
        int QueryHardwareSupport(out uint pdwHardwareSupportMask);
    }
}
