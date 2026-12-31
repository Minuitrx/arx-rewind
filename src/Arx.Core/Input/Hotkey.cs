using System.Globalization;

namespace Arx.Core.Input;

[Flags]
public enum Modifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>Un raccourci : une touche Windows (code virtuel) et ses modificateurs.</summary>
public readonly record struct Hotkey(Modifiers Modifiers, int Key)
{
    private static readonly Dictionary<string, int> Names = BuildNames();
    private static readonly Dictionary<int, string> Labels = Names
        .GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key);

    public bool IsValid => Key is > 0 and < 256 && !IsModifierKey(Key);

    /// <summary>Bouton de souris : utilisable pour parler, pas comme raccourci global.</summary>
    public bool IsMouse => Key is 0x04 or 0x05 or 0x06;

    public static bool IsModifierKey(int key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    public static Modifiers ModifierOf(int key) => key switch
    {
        0x10 or 0xA0 or 0xA1 => Modifiers.Shift,
        0x11 or 0xA2 or 0xA3 => Modifiers.Ctrl,
        0x12 or 0xA4 or 0xA5 => Modifiers.Alt,
        0x5B or 0x5C => Modifiers.Win,
        _ => Modifiers.None,
    };

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = Modifiers.None;
        int key = 0;
        foreach (string part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToUpperInvariant())
            {
                case "ALT": modifiers |= Modifiers.Alt; continue;
                case "CTRL" or "CONTROL": modifiers |= Modifiers.Ctrl; continue;
                case "SHIFT" or "MAJ": modifiers |= Modifiers.Shift; continue;
                case "WIN": modifiers |= Modifiers.Win; continue;
            }
            if (key != 0 || !TryParseKey(part, out key)) return false;
        }
        hotkey = new Hotkey(modifiers, key);
        return hotkey.IsValid;
    }

    private static bool TryParseKey(string text, out int key)
    {
        if (Names.TryGetValue(text, out key)) return true;
        return text.StartsWith("VK", StringComparison.OrdinalIgnoreCase) &&
               int.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out key);
    }

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(Modifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(Modifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(Modifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(Modifiers.Win)) parts.Add("Win");
        parts.Add(Labels.TryGetValue(Key, out string? label) ? label : $"VK{Key:X2}");
        return string.Join('+', parts);
    }

    private static Dictionary<string, int> BuildNames()
    {
        var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 24; i++) names[$"F{i}"] = 0x6F + i;
        for (char c = 'A'; c <= 'Z'; c++) names[c.ToString()] = c;
        for (char c = '0'; c <= '9'; c++) names[c.ToString()] = c;
        for (int i = 0; i <= 9; i++) names[$"Num{i}"] = 0x60 + i;
        names["Insert"] = 0x2D; names["Delete"] = 0x2E; names["Home"] = 0x24; names["End"] = 0x23;
        names["PageUp"] = 0x21; names["PageDown"] = 0x22; names["Pause"] = 0x13; names["ScrollLock"] = 0x91;
        names["PrintScreen"] = 0x2C; names["Space"] = 0x20; names["Tab"] = 0x09; names["Backspace"] = 0x08;
        names["Left"] = 0x25; names["Up"] = 0x26; names["Right"] = 0x27; names["Down"] = 0x28;
        names["Mouse3"] = 0x04; names["Mouse4"] = 0x05; names["Mouse5"] = 0x06;
        names["Num*"] = 0x6A; names["NumPlus"] = 0x6B; names["Num-"] = 0x6D; names["Num."] = 0x6E; names["Num/"] = 0x6F;
        return names;
    }
}

public enum HotkeyAction { Clip, ToggleRecording, Screenshot }

/// <summary>
/// Associe une touche à une action. La touche de clip fonctionne avec n'importe quel modificateur :
/// en jeu, Maj et Ctrl sont souvent déjà enfoncés pour courir ou s'accroupir.
/// </summary>
public sealed class HotkeyMap
{
    private readonly Dictionary<Hotkey, HotkeyAction> _exact = [];

    public HotkeyMap(Hotkey clip, Hotkey recording, Hotkey screenshot)
    {
        Clip = clip;
        // Dernier inscrit prioritaire : le clip gagne en cas de doublon.
        if (screenshot.IsValid) _exact[screenshot] = HotkeyAction.Screenshot;
        if (recording.IsValid) _exact[recording] = HotkeyAction.ToggleRecording;
        if (!clip.IsValid) return;
        _exact[clip] = HotkeyAction.Clip;
        if (!IsDedicatedKey(clip.Key)) return;
        for (int extra = 1; extra < 16; extra++)
        {
            var variant = clip with { Modifiers = clip.Modifiers | (Modifiers)extra };
            bool closesWindows = variant.Key == AltF4Key && variant.Modifiers.HasFlag(Modifiers.Alt);
            if (!closesWindows) _exact.TryAdd(variant, HotkeyAction.Clip);
        }
    }

    private const int AltF4Key = 0x73;

    /// <summary>
    /// Touches sans rôle courant avec Ctrl, Alt ou Maj. Pour une lettre, seule la combinaison exacte
    /// compte : prendre « C » ne doit pas confisquer Ctrl+C.
    /// </summary>
    private static bool IsDedicatedKey(int key) =>
        key is (>= 0x70 and <= 0x87) or 0x13 or 0x91 or (>= 0x60 and <= 0x6F);

    public Hotkey Clip { get; }

    public HotkeyAction? Match(Modifiers modifiers, int key) =>
        _exact.TryGetValue(new Hotkey(modifiers, key), out var action) ? action : null;

    /// <summary>Combinaisons à déclarer à Windows. Celles avec la touche Windows sont réservées au système.</summary>
    public IEnumerable<(Hotkey Hotkey, HotkeyAction Action)> Registrations() =>
        _exact.Where(p => !p.Key.Modifiers.HasFlag(Modifiers.Win) || p.Key == Clip)
              .Select(p => (p.Key, p.Value));
}
