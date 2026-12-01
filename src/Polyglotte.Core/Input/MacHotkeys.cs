namespace Polyglotte.Core.Input;

/// <summary>
/// Équivalents macOS (Carbon <c>RegisterEventHotKey</c>) d'un <see cref="HotkeyGesture"/> : Ctrl → Contrôle,
/// Alt → Option, Maj → Maj, Win → Cmd. Les gestes par défaut « Ctrl+Alt+M » / « Ctrl+Alt+D » deviennent donc
/// Ctrl+Option+M / Ctrl+Option+D (Cmd, réservé aux raccourcis des applications, n'est pas utilisé par défaut).
/// </summary>
public static class MacHotkeys
{
    // Masques Carbon (HIToolbox Events.h) : cmdKey, shiftKey, optionKey, controlKey.
    private const uint CmdKey = 0x0100;
    private const uint ShiftKey = 0x0200;
    private const uint OptionKey = 0x0800;
    private const uint ControlKey = 0x1000;

    private static readonly Dictionary<string, ushort> AnsiKeyCodes = BuildAnsiKeyCodes();

    /// <summary>Masque de modificateurs Carbon.</summary>
    public static uint CarbonModifiers(HotkeyModifiers modifiers)
    {
        var result = 0u;
        if (modifiers.HasFlag(HotkeyModifiers.Control)) result |= ControlKey;
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) result |= OptionKey;
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) result |= ShiftKey;
        if (modifiers.HasFlag(HotkeyModifiers.Meta)) result |= CmdKey;
        return result;
    }

    /// <summary>
    /// Code de touche virtuel macOS (kVK_*, position physique) d'une touche canonique de <see cref="HotkeyGesture"/>,
    /// ou null si le Mac n'en a pas (F21–F24, Pause, Oem8). Les lettres suivent la disposition du clavier quand
    /// <paramref name="letterLookup"/> (lettre minuscule → code de la touche qui la produit) la connaît : sur un clavier
    /// AZERTY, « A » est la touche marquée A (position du Q américain). Sinon, et pour les autres touches, table ANSI.
    /// </summary>
    public static ushort? KeyCode(string key, Func<char, ushort?>? letterLookup = null)
    {
        if (letterLookup is not null && key.Length == 1 && char.IsAsciiLetter(key[0])
            && letterLookup(char.ToLowerInvariant(key[0])) is { } fromLayout)
            return fromLayout;
        return AnsiKeyCodes.TryGetValue(key, out var code) ? code : null;
    }

    private static Dictionary<string, ushort> BuildAnsiKeyCodes()
    {
        var keys = new Dictionary<string, ushort>(StringComparer.Ordinal)
        {
            ["A"] = 0x00, ["S"] = 0x01, ["D"] = 0x02, ["F"] = 0x03, ["H"] = 0x04, ["G"] = 0x05, ["Z"] = 0x06,
            ["X"] = 0x07, ["C"] = 0x08, ["V"] = 0x09, ["B"] = 0x0B, ["Q"] = 0x0C, ["W"] = 0x0D, ["E"] = 0x0E,
            ["R"] = 0x0F, ["Y"] = 0x10, ["T"] = 0x11, ["O"] = 0x1F, ["U"] = 0x20, ["I"] = 0x22, ["P"] = 0x23,
            ["L"] = 0x25, ["J"] = 0x26, ["K"] = 0x28, ["N"] = 0x2D, ["M"] = 0x2E,

            ["1"] = 0x12, ["2"] = 0x13, ["3"] = 0x14, ["4"] = 0x15, ["6"] = 0x16, ["5"] = 0x17, ["9"] = 0x19,
            ["7"] = 0x1A, ["8"] = 0x1C, ["0"] = 0x1D,

            ["NumPad0"] = 0x52, ["NumPad1"] = 0x53, ["NumPad2"] = 0x54, ["NumPad3"] = 0x55, ["NumPad4"] = 0x56,
            ["NumPad5"] = 0x57, ["NumPad6"] = 0x58, ["NumPad7"] = 0x59, ["NumPad8"] = 0x5B, ["NumPad9"] = 0x5C,

            ["F1"] = 0x7A, ["F2"] = 0x78, ["F3"] = 0x63, ["F4"] = 0x76, ["F5"] = 0x60, ["F6"] = 0x61, ["F7"] = 0x62,
            ["F8"] = 0x64, ["F9"] = 0x65, ["F10"] = 0x6D, ["F11"] = 0x67, ["F12"] = 0x6F, ["F13"] = 0x69,
            ["F14"] = 0x6B, ["F15"] = 0x71, ["F16"] = 0x6A, ["F17"] = 0x40, ["F18"] = 0x4F, ["F19"] = 0x50,
            ["F20"] = 0x5A,

            ["Enter"] = 0x24, ["Tab"] = 0x30, ["Space"] = 0x31, ["Back"] = 0x33, ["Escape"] = 0x35,
            ["Insert"] = 0x72 /* kVK_Help : pas de touche Insert sur Mac */, ["Home"] = 0x73, ["PageUp"] = 0x74,
            ["Delete"] = 0x75 /* kVK_ForwardDelete */, ["End"] = 0x77, ["PageDown"] = 0x79,
            ["Left"] = 0x7B, ["Right"] = 0x7C, ["Down"] = 0x7D, ["Up"] = 0x7E,

            ["Multiply"] = 0x43, ["Add"] = 0x45, ["Subtract"] = 0x4E, ["Decimal"] = 0x41, ["Divide"] = 0x4B,

            // Touches OEM : position ANSI de la touche qui porte ce nom sur un clavier américain (Oem8 : aucune).
            ["Oem1"] = 0x29, ["OemPlus"] = 0x18, ["OemComma"] = 0x2B, ["OemMinus"] = 0x1B, ["OemPeriod"] = 0x2F,
            ["Oem2"] = 0x2C, ["Oem3"] = 0x32, ["Oem4"] = 0x21, ["Oem5"] = 0x2A, ["Oem6"] = 0x1E, ["Oem7"] = 0x27,
            ["Oem102"] = 0x0A /* kVK_ISO_Section */,
        };
        return keys;
    }
}
