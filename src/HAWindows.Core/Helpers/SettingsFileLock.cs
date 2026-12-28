using System.Security.Cryptography;
using System.Text;

namespace HAWindows.Helpers;

/// <summary>
/// Provides a per-file cross-process named mutex so GUI saves and DSC CLI invocations
/// never race when updating settings.json.
/// </summary>
public static partial class SettingsFileLock
{
    public static IDisposable Acquire(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath)))[..16];
        var mutexName = $@"Local\HAWindows.Settings.{hash}";
        var mutex = new Mutex(initiallyOwned: false, name: mutexName);
        bool acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(15));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                mutex.Dispose();
                throw new TimeoutException($"Timed out waiting for settings lock for '{filePath}'.");
            }

            return new MutexLease(mutex);
        }
        catch
        {
            if (acquired)
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
            mutex.Dispose();
            throw;
        }
    }

    private sealed partial class MutexLease(Mutex mutex) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            try { mutex.ReleaseMutex(); } catch { }
            mutex.Dispose();
        }
    }
}
