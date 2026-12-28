using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace HAWindows.Sensors;

public sealed class AudioOutputSensor : ISensor
{
    public string UniqueId => "audio_output";
    public string Name => "Audio Output";
    public string SensorType => "sensor";
    public string? Icon => "mdi:speaker";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var deviceId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            if (!string.IsNullOrEmpty(deviceId))
            {
                var info = await DeviceInformation.CreateFromIdAsync(deviceId);
                if (!string.IsNullOrWhiteSpace(info?.Name))
                    return info.Name;
            }
        }
        catch { }
        return "unknown";
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class AudioInputSensor : ISensor
{
    public string UniqueId => "audio_input";
    public string Name => "Audio Input";
    public string SensorType => "sensor";
    public string? Icon => "mdi:microphone";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var deviceId = MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Default);
            if (!string.IsNullOrEmpty(deviceId))
            {
                var info = await DeviceInformation.CreateFromIdAsync(deviceId);
                if (!string.IsNullOrWhiteSpace(info?.Name))
                    return info.Name;
            }
        }
        catch { }
        return "unknown";
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class AudioMutedSensor : ISensor
{
    public string UniqueId => "audio_muted";
    public string Name => "Audio Muted";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:volume-off";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        var muted = AudioVolumeSensor.TryGetSystemMute();
        return Task.FromResult<object?>(muted ?? false);
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed partial class AudioVolumeSensor : ISensor
{
    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid IidIAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly StrategyBasedComWrappers ComWrappersInstance = new();
    private const uint CLSCTX_ALL = 23;

    public string UniqueId => "audio_volume";
    public string Name => "Audio Volume";
    public string SensorType => "sensor";
    public string? Icon => "mdi:volume-high";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var volume = GetSystemVolume();
            return Task.FromResult<object?>(volume >= 0 ? volume : null);
        }
        catch
        {
            return Task.FromResult<object?>(null);
        }
    }

    private static int GetSystemVolume()
    {
        nint enumeratorPtr = 0;
        nint devicePtr = 0;
        nint volumePtr = 0;
        try
        {
            var clsid = ClsidMMDeviceEnumerator;
            var iid = IidIMMDeviceEnumerator;
            int hr = CoCreateInstance(in clsid, 0, CLSCTX_ALL, in iid, out enumeratorPtr);
            if (hr < 0 || enumeratorPtr == 0) return -1;

            var enumerator = (IMMDeviceEnumerator)ComWrappersInstance.GetOrCreateObjectForComInstance(
                enumeratorPtr, CreateObjectFlags.UniqueInstance);

            hr = enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out devicePtr);
            if (hr < 0 || devicePtr == 0) return -1;

            var device = (IMMDevice)ComWrappersInstance.GetOrCreateObjectForComInstance(
                devicePtr, CreateObjectFlags.UniqueInstance);

            var volIid = IidIAudioEndpointVolume;
            hr = device.Activate(in volIid, CLSCTX_ALL, 0, out volumePtr);
            if (hr < 0 || volumePtr == 0) return -1;

            var endpointVolume = (IAudioEndpointVolume)ComWrappersInstance.GetOrCreateObjectForComInstance(
                volumePtr, CreateObjectFlags.UniqueInstance);

            hr = endpointVolume.GetMasterVolumeLevelScalar(out float level);
            if (hr < 0) return -1;

            return Math.Clamp((int)Math.Round(level * 100f), 0, 100);
        }
        catch
        {
            return -1;
        }
        finally
        {
            if (volumePtr != 0) Marshal.Release(volumePtr);
            if (devicePtr != 0) Marshal.Release(devicePtr);
            if (enumeratorPtr != 0) Marshal.Release(enumeratorPtr);
        }
    }

    internal static bool? TryGetSystemMute()
    {
        nint enumeratorPtr = 0;
        nint devicePtr = 0;
        nint volumePtr = 0;
        try
        {
            var clsid = ClsidMMDeviceEnumerator;
            var iid = IidIMMDeviceEnumerator;
            int hr = CoCreateInstance(in clsid, 0, CLSCTX_ALL, in iid, out enumeratorPtr);
            if (hr < 0 || enumeratorPtr == 0) return null;

            var enumerator = (IMMDeviceEnumerator)ComWrappersInstance.GetOrCreateObjectForComInstance(
                enumeratorPtr, CreateObjectFlags.UniqueInstance);

            hr = enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out devicePtr);
            if (hr < 0 || devicePtr == 0) return null;

            var device = (IMMDevice)ComWrappersInstance.GetOrCreateObjectForComInstance(
                devicePtr, CreateObjectFlags.UniqueInstance);

            var volIid = IidIAudioEndpointVolume;
            hr = device.Activate(in volIid, CLSCTX_ALL, 0, out volumePtr);
            if (hr < 0 || volumePtr == 0) return null;

            var endpointVolume = (IAudioEndpointVolume)ComWrappersInstance.GetOrCreateObjectForComInstance(
                volumePtr, CreateObjectFlags.UniqueInstance);

            hr = endpointVolume.GetMute(out bool muted);
            return hr >= 0 ? muted : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (volumePtr != 0) Marshal.Release(volumePtr);
            if (devicePtr != 0) Marshal.Release(devicePtr);
            if (enumeratorPtr != 0) Marshal.Release(enumeratorPtr);
        }
    }

    public static bool TrySetSystemVolume(int percent)
    {
        nint enumeratorPtr = 0;
        nint devicePtr = 0;
        nint volumePtr = 0;
        try
        {
            var clsid = ClsidMMDeviceEnumerator;
            var iid = IidIMMDeviceEnumerator;
            int hr = CoCreateInstance(in clsid, 0, CLSCTX_ALL, in iid, out enumeratorPtr);
            if (hr < 0 || enumeratorPtr == 0) return false;

            var enumerator = (IMMDeviceEnumerator)ComWrappersInstance.GetOrCreateObjectForComInstance(
                enumeratorPtr, CreateObjectFlags.UniqueInstance);

            hr = enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out devicePtr);
            if (hr < 0 || devicePtr == 0) return false;

            var device = (IMMDevice)ComWrappersInstance.GetOrCreateObjectForComInstance(
                devicePtr, CreateObjectFlags.UniqueInstance);

            var volIid = IidIAudioEndpointVolume;
            hr = device.Activate(in volIid, CLSCTX_ALL, 0, out volumePtr);
            if (hr < 0 || volumePtr == 0) return false;

            var endpointVolume = (IAudioEndpointVolume)ComWrappersInstance.GetOrCreateObjectForComInstance(
                volumePtr, CreateObjectFlags.UniqueInstance);

            float scalar = Math.Clamp(percent, 0, 100) / 100f;
            var ctx = Guid.Empty;
            hr = endpointVolume.SetMasterVolumeLevelScalar(scalar, in ctx);
            return hr >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (volumePtr != 0) Marshal.Release(volumePtr);
            if (devicePtr != 0) Marshal.Release(devicePtr);
            if (enumeratorPtr != 0) Marshal.Release(enumeratorPtr);
        }
    }

    public static bool TrySetSystemMute(bool? mute)
    {
        nint enumeratorPtr = 0;
        nint devicePtr = 0;
        nint volumePtr = 0;
        try
        {
            var clsid = ClsidMMDeviceEnumerator;
            var iid = IidIMMDeviceEnumerator;
            int hr = CoCreateInstance(in clsid, 0, CLSCTX_ALL, in iid, out enumeratorPtr);
            if (hr < 0 || enumeratorPtr == 0) return false;

            var enumerator = (IMMDeviceEnumerator)ComWrappersInstance.GetOrCreateObjectForComInstance(
                enumeratorPtr, CreateObjectFlags.UniqueInstance);

            hr = enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out devicePtr);
            if (hr < 0 || devicePtr == 0) return false;

            var device = (IMMDevice)ComWrappersInstance.GetOrCreateObjectForComInstance(
                devicePtr, CreateObjectFlags.UniqueInstance);

            var volIid = IidIAudioEndpointVolume;
            hr = device.Activate(in volIid, CLSCTX_ALL, 0, out volumePtr);
            if (hr < 0 || volumePtr == 0) return false;

            var endpointVolume = (IAudioEndpointVolume)ComWrappersInstance.GetOrCreateObjectForComInstance(
                volumePtr, CreateObjectFlags.UniqueInstance);

            bool targetMute;
            if (mute.HasValue)
            {
                targetMute = mute.Value;
            }
            else
            {
                hr = endpointVolume.GetMute(out bool current);
                if (hr < 0) return false;
                targetMute = !current;
            }

            var ctx = Guid.Empty;
            hr = endpointVolume.SetMute(targetMute, in ctx);
            return hr >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (volumePtr != 0) Marshal.Release(volumePtr);
            if (devicePtr != 0) Marshal.Release(devicePtr);
            if (enumeratorPtr != 0) Marshal.Release(enumeratorPtr);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid rclsid,
        nint pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out nint ppv);

    [GeneratedComInterface]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    internal partial interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out nint ppDevices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out nint ppEndpoint);
    }

    [GeneratedComInterface]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    internal partial interface IMMDevice
    {
        [PreserveSig]
        int Activate(in Guid iid, uint dwClsCtx, nint pActivationParams, out nint ppInterface);
    }

    [GeneratedComInterface]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    internal partial interface IAudioEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeNotify(nint pNotify);

        [PreserveSig]
        int UnregisterControlChangeNotify(nint pNotify);

        [PreserveSig]
        int GetChannelCount(out uint pnChannelCount);

        [PreserveSig]
        int SetMasterVolumeLevel(float fLevelDB, in Guid pguidEventContext);

        [PreserveSig]
        int SetMasterVolumeLevelScalar(float fLevel, in Guid pguidEventContext);

        [PreserveSig]
        int GetMasterVolumeLevel(out float pfLevelDB);

        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float pfLevel);

        [PreserveSig]
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, in Guid pguidEventContext);

        [PreserveSig]
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, in Guid pguidEventContext);

        [PreserveSig]
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);

        [PreserveSig]
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);

        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, in Guid pguidEventContext);

        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }
}
