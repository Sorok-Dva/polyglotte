namespace Polyglotte.Core.Input;

/// <summary>Modificateurs d'un raccourci global ; mêmes valeurs que les drapeaux MOD_* de <c>RegisterHotKey</c>.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    /// <summary>Touche Windows (Cmd sur Mac).</summary>
    Meta = 8,
}

/// <summary>
/// Raccourci clavier global comme « Ctrl+Alt+M », indépendant de toute bibliothèque d'interface. Forme canonique :
/// modificateurs dans l'ordre Ctrl, Alt, Shift, Win, puis la touche (nom canonique de <see cref="KnownKeys"/>).
/// Il faut au moins un modificateur, sauf pour une touche de fonction F1–F24 qui peut être seule ; une touche de caractère (lettre, chiffre, espace, touche OEM, opérateur du pavé
/// numérique) en exige un autre que Maj,
/// sinon le raccourci global empêcherait de taper ce caractère.
/// </summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, string Key)
{
    private static readonly Dictionary<string, uint> VirtualKeys = BuildVirtualKeys();

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Return"] = "Enter", ["Esc"] = "Escape", ["Backspace"] = "Back", ["Del"] = "Delete", ["Ins"] = "Insert",
        ["Prior"] = "PageUp", ["Next"] = "PageDown", ["PgUp"] = "PageUp", ["PgDn"] = "PageDown",
        // Touches OEM : WPF et Avalonia donnent deux noms à la même touche (ToString rend l'un ou l'autre).
        ["OemSemicolon"] = "Oem1", ["OemQuestion"] = "Oem2", ["OemTilde"] = "Oem3", ["OemOpenBrackets"] = "Oem4",
        ["OemPipe"] = "Oem5", ["OemCloseBrackets"] = "Oem6", ["OemQuotes"] = "Oem7", ["OemBackslash"] = "Oem102",
    };

    /// <summary>Touches qui produisent un caractère en plus des lettres, chiffres et espace : OEM et opérateurs du pavé.</summary>
    private static readonly HashSet<string> CharacterKeys = new(StringComparer.Ordinal)
    {
        "Oem1", "OemPlus", "OemComma", "OemMinus", "OemPeriod", "Oem2", "Oem3", "Oem4", "Oem5", "Oem6", "Oem7", "Oem8",
        "Oem102", "Multiply", "Add", "Subtract", "Decimal", "Divide",
    };

    /// <summary>Noms canoniques des touches acceptées.</summary>
    public static IReadOnlyCollection<string> KnownKeys => VirtualKeys.Keys;

    /// <summary>Lit un geste (insensible à la casse, espaces tolérés) ; faux s'il est invalide.</summary>
    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = HotkeyModifiers.None;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (ParseModifier(parts[i]) is not { } m || (modifiers & m) != 0) return false;
            modifiers |= m;
        }
        if (NormalizeKey(parts[^1]) is not { } key || !IsAllowed(modifiers, key)) return false;
        gesture = new HotkeyGesture(modifiers, key);
        return true;
    }

    /// <summary>
    /// Nom canonique d'une touche (« D7 » → « 7 », « Return » → « Enter », « m » → « M »), ou null pour une touche de
    /// modification seule ou inconnue. Accepte les noms des énumérations de touches de WPF et d'Avalonia.
    /// </summary>
    public static string? NormalizeKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Trim();
        if (Aliases.TryGetValue(n, out var alias)) return alias;
        if (n.Length == 2 && (n[0] is 'D' or 'd') && char.IsAsciiDigit(n[1])) return n[1..];
        foreach (var known in VirtualKeys.Keys)
            if (string.Equals(known, n, StringComparison.OrdinalIgnoreCase)) return known;
        return null;
    }

    /// <summary>
    /// Texte d'un geste saisi (modificateurs enfoncés + touche canonique) : « Ctrl+Alt+M ». Sans modificateur, la touche
    /// seule (« F16 » est valide ; « M » sera refusée par <see cref="TryParse"/>, pour afficher l'erreur).
    /// </summary>
    public static string Format(HotkeyModifiers modifiers, string key)
    {
        var parts = new List<string>(5);
        if (modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(HotkeyModifiers.Meta)) parts.Add("Win");
        parts.Add(key);
        return string.Join("+", parts);
    }

    /// <summary>Code de touche virtuelle Windows (VK_*) d'une touche canonique ; 0 si inconnue.</summary>
    public static uint WindowsVirtualKey(string key) => VirtualKeys.GetValueOrDefault(key);

    public override string ToString() => Format(Modifiers, Key);

    private static HotkeyModifiers? ParseModifier(string text) => text.ToLowerInvariant() switch
    {
        "ctrl" or "control" => HotkeyModifiers.Control,
        "alt" => HotkeyModifiers.Alt,
        "shift" => HotkeyModifiers.Shift,
        "win" or "windows" or "meta" or "cmd" => HotkeyModifiers.Meta,
        _ => null,
    };

    /// <summary>Vrai pour « F1 » … « F24 ».</summary>
    public static bool IsFunctionKey(string key) =>
        key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var n) && n is >= 1 and <= 24;

    private static bool IsAllowed(HotkeyModifiers modifiers, string key)
    {
        if (modifiers == HotkeyModifiers.None) return IsFunctionKey(key); // F1–F24 seules : jamais saisies comme texte
        var isCharacter = key == "Space" || (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) || CharacterKeys.Contains(key);
        return !isCharacter || (modifiers & ~HotkeyModifiers.Shift) != 0;
    }

    private static Dictionary<string, uint> BuildVirtualKeys()
    {
        var keys = new Dictionary<string, uint>(StringComparer.Ordinal);
        for (var c = 'A'; c <= 'Z'; c++) keys[c.ToString()] = c;
        for (var d = 0; d <= 9; d++)
        {
            keys[d.ToString()] = (uint)('0' + d);
            keys["NumPad" + d] = (uint)(0x60 + d);
        }
        for (var f = 1; f <= 24; f++) keys["F" + f] = (uint)(0x70 + f - 1);
        keys["Back"] = 0x08;
        keys["Tab"] = 0x09;
        keys["Enter"] = 0x0D;
        keys["Pause"] = 0x13;
        keys["Escape"] = 0x1B;
        keys["Space"] = 0x20;
        keys["PageUp"] = 0x21;
        keys["PageDown"] = 0x22;
        keys["End"] = 0x23;
        keys["Home"] = 0x24;
        keys["Left"] = 0x25;
        keys["Up"] = 0x26;
        keys["Right"] = 0x27;
        keys["Down"] = 0x28;
        keys["Insert"] = 0x2D;
        keys["Delete"] = 0x2E;
        // Opérateurs du pavé numérique (VK_MULTIPLY…VK_DIVIDE ; VK_SEPARATOR n'existe pas sur les claviers courants).
        keys["Multiply"] = 0x6A;
        keys["Add"] = 0x6B;
        keys["Subtract"] = 0x6D;
        keys["Decimal"] = 0x6E;
        keys["Divide"] = 0x6F;
        // Touches OEM (VK_OEM_1…VK_OEM_8, VK_OEM_102) : le caractère dépend de la disposition du clavier.
        keys["Oem1"] = 0xBA;
        keys["OemPlus"] = 0xBB;
        keys["OemComma"] = 0xBC;
        keys["OemMinus"] = 0xBD;
        keys["OemPeriod"] = 0xBE;
        keys["Oem2"] = 0xBF;
        keys["Oem3"] = 0xC0;
        keys["Oem4"] = 0xDB;
        keys["Oem5"] = 0xDC;
        keys["Oem6"] = 0xDD;
        keys["Oem7"] = 0xDE;
        keys["Oem8"] = 0xDF;
        keys["Oem102"] = 0xE2;
        return keys;
    }
}
