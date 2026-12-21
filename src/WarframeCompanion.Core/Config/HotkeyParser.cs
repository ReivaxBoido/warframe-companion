namespace WarframeCompanion.Core.Config;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

public sealed record HotkeySpec(HotkeyModifiers Modifiers, string KeyName, int VirtualKeyCode);

public static class HotkeyParser
{
    private static readonly Dictionary<string, (string CanonicalName, int VirtualKeyCode, bool AllowStandalone)> SupportedKeys =
        BuildSupportedKeys();

    private static readonly Dictionary<int, (string CanonicalName, bool AllowStandalone)> KeysByVirtualCode =
        SupportedKeys.Values
            .GroupBy(entry => entry.VirtualKeyCode)
            .ToDictionary(group => group.Key, group => (group.First().CanonicalName, group.First().AllowStandalone));

    public static bool TryParse(string? text, out HotkeySpec? spec)
    {
        spec = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        string? keyToken = null;

        foreach (var part in parts)
        {
            if (TryParseModifier(part, out var modifier))
            {
                modifiers |= modifier;
                continue;
            }

            if (keyToken is not null)
            {
                return false;
            }

            keyToken = part;
        }

        if (keyToken is null || !SupportedKeys.TryGetValue(keyToken, out var keyEntry))
        {
            return false;
        }

        if (modifiers == HotkeyModifiers.None && !keyEntry.AllowStandalone)
        {
            return false;
        }

        spec = new HotkeySpec(modifiers, keyEntry.CanonicalName, keyEntry.VirtualKeyCode);
        return true;
    }

    public static bool TryFormat(HotkeyModifiers modifiers, int virtualKeyCode, out string formatted)
    {
        formatted = string.Empty;
        if (!KeysByVirtualCode.TryGetValue(virtualKeyCode, out var keyEntry))
        {
            return false;
        }

        if (modifiers == HotkeyModifiers.None && !keyEntry.AllowStandalone)
        {
            return false;
        }

        formatted = Format(new HotkeySpec(modifiers, keyEntry.CanonicalName, virtualKeyCode));
        return true;
    }

    public static string Format(HotkeySpec spec)
    {
        var tokens = new List<string>(5);
        if (spec.Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            tokens.Add("Ctrl");
        }

        if (spec.Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            tokens.Add("Alt");
        }

        if (spec.Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            tokens.Add("Shift");
        }

        if (spec.Modifiers.HasFlag(HotkeyModifiers.Win))
        {
            tokens.Add("Win");
        }

        tokens.Add(spec.KeyName);
        return string.Join('+', tokens);
    }

    private static bool TryParseModifier(string token, out HotkeyModifiers modifier)
    {
        switch (token.ToLowerInvariant())
        {
            case "ctrl":
            case "control":
                modifier = HotkeyModifiers.Control;
                return true;
            case "alt":
                modifier = HotkeyModifiers.Alt;
                return true;
            case "shift":
                modifier = HotkeyModifiers.Shift;
                return true;
            case "win":
            case "windows":
                modifier = HotkeyModifiers.Win;
                return true;
            default:
                modifier = HotkeyModifiers.None;
                return false;
        }
    }

    private static Dictionary<string, (string CanonicalName, int VirtualKeyCode, bool AllowStandalone)> BuildSupportedKeys()
    {
        var map = new Dictionary<string, (string, int, bool)>(StringComparer.OrdinalIgnoreCase);

        for (var number = 1; number <= 12; number++)
        {
            var name = $"F{number}";
            map[name] = (name, 0x70 + (number - 1), true);
        }

        map["Insert"] = ("Insert", 0x2D, true);
        map["Home"] = ("Home", 0x24, true);
        map["PageUp"] = ("PageUp", 0x21, true);
        map["PageDown"] = ("PageDown", 0x22, true);
        map["Pause"] = ("Pause", 0x13, true);
        map["PrintScreen"] = ("PrintScreen", 0x2C, true);

        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            var name = letter.ToString();
            map[name] = (name, letter, false);
        }

        for (var digit = '0'; digit <= '9'; digit++)
        {
            var name = digit.ToString();
            map[name] = (name, digit, false);
        }

        return map;
    }
}
