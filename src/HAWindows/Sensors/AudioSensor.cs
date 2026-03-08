using System.Management;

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

    public Task<object> GetStateAsync()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Status FROM Win32_SoundDevice WHERE Status='OK'");
            foreach (var obj in searcher.Get())
            {
                return Task.FromResult<object>(obj["Name"]?.ToString() ?? "Unknown");
            }
        }
        catch { }
        return Task.FromResult<object>("unknown");
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class AudioVolumeSensor : ISensor
{
    public string UniqueId => "audio_volume";
    public string Name => "Audio Volume";
    public string SensorType => "sensor";
    public string? Icon => "mdi:volume-high";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        // Volume requires COM interop with IAudioEndpointVolume.
        // Use a WMI/PowerShell fallback approach.
        try
        {
            var volume = GetSystemVolume();
            return Task.FromResult<object>(volume);
        }
        catch
        {
            return Task.FromResult<object>("unknown");
        }
    }

    private static int GetSystemVolume()
    {
        try
        {
            var deviceEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            try
            {
                deviceEnumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device);
                try
                {
                    device.Activate(typeof(IAudioEndpointVolume).GUID, 0, IntPtr.Zero, out var endpointVolume);
                    try
                    {
                        var audioEndpoint = (IAudioEndpointVolume)endpointVolume;
                        audioEndpoint.GetMasterVolumeLevelScalar(out float level);
                        return (int)(level * 100);
                    }
                    finally
                    {
                        System.Runtime.InteropServices.Marshal.ReleaseComObject(endpointVolume);
                    }
                }
                finally
                {
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(device);
                }
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(deviceEnumerator);
            }
        }
        catch
        {
            return -1;
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    // COM Interop for Windows Audio
    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    private enum EDataFlow { eRender, eCapture, eAll }
    private enum ERole { eConsole, eMultimedia, eCommunications }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int NotImpl1();
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role,
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Interface)] out IMMDevice device);
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(
            [System.Runtime.InteropServices.In] ref Guid iid,
            [System.Runtime.InteropServices.In] int dwClsCtx,
            [System.Runtime.InteropServices.In] IntPtr pActivationParams,
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.IUnknown)] out object ppInterface);
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int NotImpl1(); // RegisterControlChangeNotify
        int NotImpl2(); // UnregisterControlChangeNotify
        int GetChannelCount(out int pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
    }
}
