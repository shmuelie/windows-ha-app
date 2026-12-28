using System.Runtime.InteropServices;
using System.Text;

namespace HAWindows.Helpers;

/// <summary>
/// Encrypts and decrypts sensitive settings strings using Windows DPAPI (CurrentUser scope).
/// Fully Native AOT compatible via source-generated crypt32.dll LibraryImport.
/// </summary>
public static partial class SecretProtector
{
    public const string ProtectedPrefix = "dpapi:";
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    public static bool IsProtected(string? value) =>
        !string.IsNullOrEmpty(value) && value.StartsWith(ProtectedPrefix, StringComparison.Ordinal);

    public static string? Protect(string? plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
            return plaintext;

        if (IsProtected(plaintext))
            return plaintext;

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var inHandle = GCHandle.Alloc(plainBytes, GCHandleType.Pinned);
        var outBlob = default(DATA_BLOB);
        try
        {
            var inBlob = new DATA_BLOB
            {
                cbData = (uint)plainBytes.Length,
                pbData = inHandle.AddrOfPinnedObject(),
            };

            if (!CryptProtectData(ref inBlob, null, nint.Zero, nint.Zero, nint.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
            {
                throw new InvalidOperationException($"CryptProtectData failed with Win32 error {Marshal.GetLastWin32Error()}.");
            }

            var protectedBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, protectedBytes, 0, protectedBytes.Length);
            return ProtectedPrefix + Convert.ToBase64String(protectedBytes);
        }
        finally
        {
            inHandle.Free();
            Array.Clear(plainBytes);
            if (outBlob.pbData != nint.Zero)
                LocalFree(outBlob.pbData);
        }
    }

    public static string? Unprotect(string? value, out bool wasPlaintext)
    {
        wasPlaintext = false;
        if (string.IsNullOrEmpty(value))
            return value;

        if (!IsProtected(value))
        {
            wasPlaintext = true;
            return value;
        }

        var protectedBytes = Convert.FromBase64String(value[ProtectedPrefix.Length..]);
        var inHandle = GCHandle.Alloc(protectedBytes, GCHandleType.Pinned);
        var outBlob = default(DATA_BLOB);
        try
        {
            var inBlob = new DATA_BLOB
            {
                cbData = (uint)protectedBytes.Length,
                pbData = inHandle.AddrOfPinnedObject(),
            };

            if (!CryptUnprotectData(ref inBlob, nint.Zero, nint.Zero, nint.Zero, nint.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
            {
                return null;
            }

            var plainBytes = new byte[outBlob.cbData];
            try
            {
                Marshal.Copy(outBlob.pbData, plainBytes, 0, plainBytes.Length);
                return Encoding.UTF8.GetString(plainBytes);
            }
            finally
            {
                Array.Clear(plainBytes);
            }
        }
        finally
        {
            inHandle.Free();
            if (outBlob.pbData != nint.Zero)
                LocalFree(outBlob.pbData);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public uint cbData;
        public nint pbData;
    }

    [LibraryImport("crypt32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        nint ppszDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint LocalFree(nint hMem);
}

/// <summary>
/// DPAPI-backed <see cref="Services.ISecretProtector"/> for full-trust Windows desktop.
/// </summary>
public sealed class DpapiSecretProtector : Services.ISecretProtector
{
    public static DpapiSecretProtector Instance { get; } = new();

    public string? Protect(string? plaintext) => SecretProtector.Protect(plaintext);

    public string? Unprotect(string? stored, out bool wasPlaintext) =>
        SecretProtector.Unprotect(stored, out wasPlaintext);
}
