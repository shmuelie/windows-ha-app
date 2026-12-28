namespace HAWindows.Services;

/// <summary>
/// Encrypts and decrypts sensitive strings persisted in application settings.
/// </summary>
public interface ISecretProtector
{
    string? Protect(string? plaintext);
    string? Unprotect(string? stored, out bool wasPlaintext);
}

/// <summary>
/// Plaintext passthrough implementation used as a fallback or test double when no platform secret protector is supplied.
/// </summary>
public sealed class PassthroughSecretProtector : ISecretProtector
{
    public static PassthroughSecretProtector Instance { get; } = new();

    public string? Protect(string? plaintext) => plaintext;

    public string? Unprotect(string? stored, out bool wasPlaintext)
    {
        wasPlaintext = false;
        return stored;
    }
}
