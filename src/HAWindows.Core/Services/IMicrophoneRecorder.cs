using System.Threading.Channels;

namespace HAWindows.Services;

/// <summary>
/// Captures 16 kHz, 16-bit mono PCM audio chunks for Home Assistant Assist STT pipelines.
/// </summary>
public interface IMicrophoneRecorder : IDisposable
{
    public const int DefaultSampleRate = 16000;

    ChannelReader<byte[]> Start();
    Task StopAsync();
}

/// <summary>
/// Creates platform-specific <see cref="IMicrophoneRecorder"/> instances (Win32 winmm on desktop, MediaCapture on UWP).
/// </summary>
public interface IMicrophoneRecorderFactory
{
    IMicrophoneRecorder Create();
}
