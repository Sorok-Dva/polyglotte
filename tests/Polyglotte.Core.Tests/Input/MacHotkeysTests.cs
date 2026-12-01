using Polyglotte.Core.Input;

namespace Polyglotte.Core.Tests.Input;

public class MacHotkeysTests
{
    [Fact]
    public void DefaultGestures_MapToControlOption()
    {
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+M", out var mute));
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+D", out var direct));
        Assert.Equal(0x1800u, MacHotkeys.CarbonModifiers(mute.Modifiers)); // controlKey | optionKey
        Assert.Equal((ushort)0x2E, MacHotkeys.KeyCode(mute.Key)); // kVK_ANSI_M
        Assert.Equal((ushort)0x02, MacHotkeys.KeyCode(direct.Key)); // kVK_ANSI_D
    }

    [Theory]
    [InlineData(HotkeyModifiers.Control, 0x1000u)]
    [InlineData(HotkeyModifiers.Alt, 0x0800u)]
    [InlineData(HotkeyModifiers.Shift, 0x0200u)]
    [InlineData(HotkeyModifiers.Meta, 0x0100u)]
    [InlineData(HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Alt | HotkeyModifiers.Meta, 0x1B00u)]
    [InlineData(HotkeyModifiers.None, 0u)]
    public void CarbonModifiers_MatchHiToolboxMasks(HotkeyModifiers modifiers, uint expected) =>
        Assert.Equal(expected, MacHotkeys.CarbonModifiers(modifiers));

    [Theory]
    [InlineData("A", 0x00)]
    [InlineData("S", 0x01)]
    [InlineData("Q", 0x0C)]
    [InlineData("Z", 0x06)]
    [InlineData("1", 0x12)]
    [InlineData("5", 0x17)]
    [InlineData("0", 0x1D)]
    [InlineData("Space", 0x31)]
    [InlineData("Enter", 0x24)]
    [InlineData("Escape", 0x35)]
    [InlineData("Back", 0x33)]
    [InlineData("Delete", 0x75)]
    [InlineData("Tab", 0x30)]
    [InlineData("F13", 0x69)]
    [InlineData("F14", 0x6B)]
    [InlineData("F15", 0x71)]
    [InlineData("F16", 0x6A)]
    [InlineData("F17", 0x40)]
    [InlineData("F18", 0x4F)]
    [InlineData("F19", 0x50)]
    [InlineData("F20", 0x5A)]
    [InlineData("F1", 0x7A)]
    [InlineData("F5", 0x60)]
    [InlineData("F12", 0x6F)]
    [InlineData("Left", 0x7B)]
    [InlineData("Up", 0x7E)]
    [InlineData("PageDown", 0x79)]
    [InlineData("Home", 0x73)]
    [InlineData("NumPad0", 0x52)]
    [InlineData("NumPad9", 0x5C)]
    public void KeyCode_AnsiTable(string key, int expected) => Assert.Equal((ushort)expected, MacHotkeys.KeyCode(key));

    [Theory]
    [InlineData("F21")]
    [InlineData("F24")]
    [InlineData("Pause")]
    [InlineData("Banana")]
    [InlineData("")]
    public void KeyCode_KeysWithoutMacEquivalent_AreNull(string key) => Assert.Null(MacHotkeys.KeyCode(key));

    [Fact]
    public void EveryKnownKey_ExceptDocumentedOnes_HasAKeyCode()
    {
        var missing = HotkeyGesture.KnownKeys.Where(k => MacHotkeys.KeyCode(k) is null).Order().ToList();
        Assert.Equal(["F21", "F22", "F23", "F24", "Oem8", "Pause"], missing);
    }

    [Fact]
    public void KeyCode_LettersFollowTheKeyboardLayout()
    {
        // AZERTY : la touche « A » est à la place du Q américain, « M » à celle du point-virgule.
        var azerty = new Dictionary<char, ushort> { ['a'] = 0x0C, ['q'] = 0x00, ['m'] = 0x29, ['z'] = 0x0D, ['w'] = 0x06 };
        ushort? Lookup(char c) => azerty.TryGetValue(c, out var code) ? code : null;

        Assert.Equal((ushort)0x0C, MacHotkeys.KeyCode("A", Lookup));
        Assert.Equal((ushort)0x29, MacHotkeys.KeyCode("M", Lookup));
        Assert.Equal((ushort)0x02, MacHotkeys.KeyCode("D", Lookup)); // absente de la disposition : table ANSI
        Assert.Equal((ushort)0x12, MacHotkeys.KeyCode("1", Lookup)); // chiffres : position physique (pas de recherche)
        Assert.Equal((ushort)0x7A, MacHotkeys.KeyCode("F1", Lookup));
    }

    [Fact]
    public void KeyCode_LookupIsAskedForLowercaseLettersOnly()
    {
        var asked = new List<char>();
        ushort? Lookup(char c) { asked.Add(c); return null; }
        MacHotkeys.KeyCode("M", Lookup);
        MacHotkeys.KeyCode("7", Lookup);
        MacHotkeys.KeyCode("Space", Lookup);
        Assert.Equal(['m'], asked);
    }

    [Theory]
    [InlineData("OemPlus", 0x18)]   // kVK_ANSI_Equal
    [InlineData("OemMinus", 0x1B)]  // kVK_ANSI_Minus
    [InlineData("OemComma", 0x2B)]  // kVK_ANSI_Comma
    [InlineData("OemPeriod", 0x2F)] // kVK_ANSI_Period
    [InlineData("Oem1", 0x29)]      // kVK_ANSI_Semicolon
    [InlineData("Oem2", 0x2C)]      // kVK_ANSI_Slash
    [InlineData("Oem3", 0x32)]      // kVK_ANSI_Grave
    [InlineData("Oem4", 0x21)]      // kVK_ANSI_LeftBracket
    [InlineData("Oem5", 0x2A)]      // kVK_ANSI_Backslash
    [InlineData("Oem6", 0x1E)]      // kVK_ANSI_RightBracket
    [InlineData("Oem7", 0x27)]      // kVK_ANSI_Quote
    [InlineData("Oem102", 0x0A)]    // kVK_ISO_Section
    [InlineData("Multiply", 0x43)]
    [InlineData("Add", 0x45)]
    [InlineData("Subtract", 0x4E)]
    [InlineData("Decimal", 0x41)]
    [InlineData("Divide", 0x4B)]
    public void KeyCode_OemAndNumpadOperators(string key, int expected) =>
        Assert.Equal((ushort)expected, MacHotkeys.KeyCode(key));
}
