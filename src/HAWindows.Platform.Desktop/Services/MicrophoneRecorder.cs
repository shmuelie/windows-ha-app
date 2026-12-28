using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace HAWindows.Services;

/// <summary>
/// Captures 16 kHz, 16-bit mono PCM microphone audio using Win32 winmm.dll (Native AOT safe, no extra packages).
/// Streams audio chunks into an async channel for Home Assistant Assist STT pipelines.
/// </summary>
public sealed partial class MicrophoneRecorder : IMicrophoneRecorder
{
    public const int SampleRate = IMicrophoneRecorder.DefaultSampleRate;
    private const ushort BitsPerSample = 16;
    private const ushort Channels = 1;
    private const int BufferCount = 4;
    private const int BufferBytes = 3200; // 100 ms of 16 kHz 16-bit mono PCM

    private const uint WAVE_MAPPER = 0xFFFFFFFF;
    private const ushort WAVE_FORMAT_PCM = 1;
    private const uint CALLBACK_EVENT = 0x00050000;
    private const uint WHDR_DONE = 0x00000001;

    private nint _hWaveIn;
    private AutoResetEvent? _bufferEvent;
    private CancellationTokenSource? _cts;
    private Task? _pumpTask;
    private Channel<byte[]>? _channel;
    private bool _disposed;

    public ChannelReader<byte[]> Start()
    {
        if (_hWaveIn != 0)
            throw new InvalidOperationException("Microphone recording is already active.");

        _channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = true,
            SingleReader = true,
        });

        _bufferEvent = new AutoResetEvent(false);
        var format = new WAVEFORMATEX
        {
            wFormatTag = WAVE_FORMAT_PCM,
            nChannels = Channels,
            nSamplesPerSec = SampleRate,
            wBitsPerSample = BitsPerSample,
            nBlockAlign = (ushort)(Channels * (BitsPerSample / 8)),
            nAvgBytesPerSec = SampleRate * Channels * (BitsPerSample / 8),
            cbSize = 0,
        };

        var eventHandle = _bufferEvent.SafeWaitHandle.DangerousGetHandle();
        var openRes = waveInOpen(out _hWaveIn, WAVE_MAPPER, in format, eventHandle, 0, CALLBACK_EVENT);
        if (openRes != 0 || _hWaveIn == 0)
        {
            _bufferEvent.Dispose();
            _bufferEvent = null;
            throw new InvalidOperationException($"Unable to open default microphone (winmm error {openRes}).");
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var writer = _channel.Writer;
        var hWaveIn = _hWaveIn;
        var ev = _bufferEvent;

        _pumpTask = Task.Run(() => CaptureLoop(hWaveIn, ev, writer, ct), CancellationToken.None);
        return _channel.Reader;
    }

    public async Task StopAsync()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
        }

        var hWave = _hWaveIn;
        if (hWave != 0)
        {
            try { waveInStop(hWave); } catch { }
            try { waveInReset(hWave); } catch { }
        }

        try { _bufferEvent?.Set(); } catch { }

        if (_pumpTask != null)
        {
            try { await _pumpTask; } catch { }
            _pumpTask = null;
        }

        if (_hWaveIn != 0)
        {
            try { waveInClose(_hWaveIn); } catch { }
            _hWaveIn = 0;
        }

        _bufferEvent?.Dispose();
        _bufferEvent = null;
        cts?.Dispose();
        _channel?.Writer.TryComplete();
    }

    private static void CaptureLoop(
        nint hWaveIn,
        AutoResetEvent bufferEvent,
        ChannelWriter<byte[]> writer,
        CancellationToken ct)
    {
        var headerSize = Marshal.SizeOf<WAVEHDR>();
        var headers = new nint[BufferCount];
        var buffers = new nint[BufferCount];

        try
        {
            for (int i = 0; i < BufferCount; i++)
            {
                buffers[i] = Marshal.AllocHGlobal(BufferBytes);
                headers[i] = Marshal.AllocHGlobal(headerSize);
                var hdr = new WAVEHDR
                {
                    lpData = buffers[i],
                    dwBufferLength = BufferBytes,
                };
                Marshal.StructureToPtr(hdr, headers[i], false);
                waveInPrepareHeader(hWaveIn, headers[i], (uint)headerSize);
                waveInAddBuffer(hWaveIn, headers[i], (uint)headerSize);
            }

            waveInStart(hWaveIn);

            while (!ct.IsCancellationRequested)
            {
                bufferEvent.WaitOne(100);
                if (ct.IsCancellationRequested)
                    break;

                for (int i = 0; i < BufferCount; i++)
                {
                    var hdr = Marshal.PtrToStructure<WAVEHDR>(headers[i]);
                    if ((hdr.dwFlags & WHDR_DONE) == 0)
                        continue;

                    if (hdr.dwBytesRecorded > 0 && hdr.dwBytesRecorded <= BufferBytes)
                    {
                        var chunk = new byte[hdr.dwBytesRecorded];
                        Marshal.Copy(hdr.lpData, chunk, 0, chunk.Length);
                        writer.TryWrite(chunk);
                    }

                    if (!ct.IsCancellationRequested)
                    {
                        hdr.dwBytesRecorded = 0;
                        hdr.dwFlags &= ~WHDR_DONE;
                        Marshal.StructureToPtr(hdr, headers[i], false);
                        waveInAddBuffer(hWaveIn, headers[i], (uint)headerSize);
                    }
                }
            }
        }
        finally
        {
            try { waveInStop(hWaveIn); } catch { }
            try { waveInReset(hWaveIn); } catch { }
            for (int i = 0; i < BufferCount; i++)
            {
                if (headers[i] != 0)
                {
                    try { waveInUnprepareHeader(hWaveIn, headers[i], (uint)headerSize); } catch { }
                    Marshal.FreeHGlobal(headers[i]);
                }
                if (buffers[i] != 0)
                    Marshal.FreeHGlobal(buffers[i]);
            }
            writer.TryComplete();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ = StopAsync();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public nint lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public nint dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public nint lpNext;
        public nint reserved;
    }

    [LibraryImport("winmm.dll")]
    private static partial uint waveInOpen(
        out nint phwi,
        uint uDeviceID,
        in WAVEFORMATEX pwfx,
        nint dwCallback,
        nint dwInstance,
        uint fdwOpen);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInPrepareHeader(nint hwi, nint pwh, uint cbwh);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInUnprepareHeader(nint hwi, nint pwh, uint cbwh);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInAddBuffer(nint hwi, nint pwh, uint cbwh);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInStart(nint hwi);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInStop(nint hwi);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInReset(nint hwi);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInClose(nint hwi);
}

/// <summary>
/// Creates Win32 winmm.dll <see cref="MicrophoneRecorder"/> instances on full-trust Windows desktop.
/// </summary>
public sealed class Win32MicrophoneRecorderFactory : IMicrophoneRecorderFactory
{
    public static Win32MicrophoneRecorderFactory Default { get; } = new();

    public IMicrophoneRecorder Create() => new MicrophoneRecorder();
}
