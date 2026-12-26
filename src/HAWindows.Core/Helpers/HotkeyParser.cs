namespace HAWindows.Helpers;

public readonly record struct ParsedHotkey(uint Modifiers, uint VirtualKey, string CanonicalDisplay);

/// <summary>
/// Parses human-readable hotkey chords (e.g. "Ctrl+Alt+A") into Win32 RegisterHotKey modifiers and virtual key codes.
/// </summary>
public static class HotkeyParser
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    public static readonly string[] SupportedPresets =
    [
        "Ctrl+Alt+A",
        "Ctrl+Shift+A",
        "Ctrl+Alt+H",
        "Alt+Shift+A",
        "Alt+Space",
    ];

    public static bool TryParse(string? hotkeyText, out ParsedHotkey parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(hotkeyText))
            return false;

        var parts = hotkeyText.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return false;

        uint modifiers = 0;
        uint vk = 0;
        string? keyName = null;

        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= MOD_CONTROL;
                    break;
                case "alt":
                    modifiers |= MOD_ALT;
                    break;
                case "shift":
                    modifiers |= MOD_SHIFT;
                    break;
                case "win":
                case "meta":
                    modifiers |= MOD_WIN;
                    break;
                default:
                    if (vk != 0)
                        return false; // multiple main keys
                    if (!TryParseKey(part, out vk, out keyName))
                        return false;
                    break;
            }
        }

        if (modifiers == 0 || vk == 0 || keyName == null)
            return false;

        var labels = new List<string>();
        if ((modifiers & MOD_CONTROL) != 0) labels.Add("Ctrl");
        if ((modifiers & MOD_ALT) != 0) labels.Add("Alt");
        if ((modifiers & MOD_SHIFT) != 0) labels.Add("Shift");
        if ((modifiers & MOD_WIN) != 0) labels.Add("Win");
        labels.Add(keyName);

        parsed = new ParsedHotkey(modifiers | MOD_NOREPEAT, vk, string.Join("+", labels));
        return true;
    }

    private static bool TryParseKey(string token, out uint vk, out string name)
    {
        vk = 0;
        name = "";
        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = c;
                name = c.ToString();
                return true;
            }
        }

        if (string.Equals(token, "space", StringComparison.OrdinalIgnoreCase))
        {
            vk = 0x20;
            name = "Space";
            return true;
        }

        if (token.StartsWith('F') || token.StartsWith('f'))
        {
            if (int.TryParse(token.AsSpan(1), out var fNum) && fNum is >= 1 and <= 12)
            {
                vk = (uint)(0x6F + fNum); // VK_F1 = 0x70
                name = $"F{fNum}";
                return true;
            }
        }

        return false;
    }
}
