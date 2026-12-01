using Polyglotte.Core.Input;

namespace Polyglotte.Core.Tests.Input;

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("F16", HotkeyModifiers.None, "F16")]
    [InlineData("f1", HotkeyModifiers.None, "F1")]
    [InlineData("F24", HotkeyModifiers.None, "F24")]
    [InlineData("Ctrl+F16", HotkeyModifiers.Control, "F16")]
    [InlineData("Ctrl+Alt+M", HotkeyModifiers.Control | HotkeyModifiers.Alt, "M")]
    [InlineData("ctrl+alt+d", HotkeyModifiers.Control | HotkeyModifiers.Alt, "D")]
    [InlineData(" Control + Shift + F5 ", HotkeyModifiers.Control | HotkeyModifiers.Shift, "F5")]
    [InlineData("Shift+F12", HotkeyModifiers.Shift, "F12")]
    [InlineData("Win+Alt+1", HotkeyModifiers.Meta | HotkeyModifiers.Alt, "1")]
    [InlineData("Windows+Space", HotkeyModifiers.Meta, "Space")]
    [InlineData("Ctrl+D7", HotkeyModifiers.Control, "7")]
    [InlineData("Alt+NumPad3", HotkeyModifiers.Alt, "NumPad3")]
    [InlineData("Ctrl+Prior", HotkeyModifiers.Control, "PageUp")]
    [InlineData("Ctrl+Return", HotkeyModifiers.Control, "Enter")]
    public void TryParse_AcceptsValidGestures(string text, HotkeyModifiers modifiers, string key)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(modifiers, gesture.Modifiers);
        Assert.Equal(key, gesture.Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("M")]            // aucun modificateur
    [InlineData("Ctrl+Alt")]     // aucune touche
    [InlineData("Ctrl+Alt+")]    // touche vide
    [InlineData("Ctrl+Ctrl+M")]  // modificateur répété
    [InlineData("Ctrl+M+K")]     // deux touches
    [InlineData("Ctrl+Hyper+M")] // modificateur inconnu
    [InlineData("Ctrl+Alt+Banana")]
    [InlineData("Shift+M")]      // touche de caractère avec Maj seule : bloquerait la saisie du « M »
    [InlineData("Shift+5")]
    [InlineData("Shift+Space")]
    [InlineData("Space")]
    [InlineData("Escape")]
    [InlineData("F25")]
    public void TryParse_RejectsInvalidGestures(string? text) => Assert.False(HotkeyGesture.TryParse(text, out _));

    [Theory]
    [InlineData("Ctrl+Alt+M", "Ctrl+Alt+M")]
    [InlineData("alt+ctrl+m", "Ctrl+Alt+M")]
    [InlineData("Shift+Win+Ctrl+Alt+F1", "Ctrl+Alt+Shift+Win+F1")]
    [InlineData("Control+Next", "Ctrl+PageDown")]
    public void ToString_IsCanonical(string text, string expected)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(expected, gesture.ToString());
        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var again));
        Assert.Equal(gesture, again);
    }

    [Fact]
    public void SameGesture_WrittenDifferently_IsEqual()
    {
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+M", out var a));
        Assert.True(HotkeyGesture.TryParse("alt+control+m", out var b));
        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData("A", "A")]
    [InlineData("z", "Z")]
    [InlineData("D0", "0")]
    [InlineData("9", "9")]
    [InlineData("F24", "F24")]
    [InlineData("numpad0", "NumPad0")]
    [InlineData("Return", "Enter")]
    [InlineData("Esc", "Escape")]
    [InlineData("Backspace", "Back")]
    [InlineData("Del", "Delete")]
    [InlineData("Next", "PageDown")]
    public void NormalizeKey_MapsAliases(string name, string expected) => Assert.Equal(expected, HotkeyGesture.NormalizeKey(name));

    [Theory]
    [InlineData("LeftCtrl")]
    [InlineData("RightAlt")]
    [InlineData("LeftShift")]
    [InlineData("LWin")]
    [InlineData("F25")]
    [InlineData("None")]
    [InlineData("")]
    public void NormalizeKey_RejectsModifiersAndUnknownKeys(string name) => Assert.Null(HotkeyGesture.NormalizeKey(name));

    [Theory]
    [InlineData(HotkeyModifiers.Control | HotkeyModifiers.Alt, "M", "Ctrl+Alt+M")]
    [InlineData(HotkeyModifiers.None, "M", "M")] // refusé ensuite par TryParse : l'erreur s'affiche
    [InlineData(HotkeyModifiers.None, "F16", "F16")]
    [InlineData(HotkeyModifiers.Shift, "F3", "Shift+F3")]
    public void Format_BuildsGestureText(HotkeyModifiers modifiers, string key, string expected) =>
        Assert.Equal(expected, HotkeyGesture.Format(modifiers, key));

    [Theory]
    [InlineData("F13", 0x7C)]
    [InlineData("F16", 0x7F)]
    [InlineData("F20", 0x83)]
    [InlineData("F24", 0x87)]
    [InlineData("M", 0x4D)]
    [InlineData("A", 0x41)]
    [InlineData("0", 0x30)]
    [InlineData("9", 0x39)]
    [InlineData("F1", 0x70)]
    [InlineData("NumPad0", 0x60)]
    [InlineData("NumPad9", 0x69)]
    [InlineData("Space", 0x20)]
    [InlineData("Enter", 0x0D)]
    [InlineData("Escape", 0x1B)]
    [InlineData("Back", 0x08)]
    [InlineData("Tab", 0x09)]
    [InlineData("Pause", 0x13)]
    [InlineData("PageUp", 0x21)]
    [InlineData("PageDown", 0x22)]
    [InlineData("End", 0x23)]
    [InlineData("Home", 0x24)]
    [InlineData("Left", 0x25)]
    [InlineData("Up", 0x26)]
    [InlineData("Right", 0x27)]
    [InlineData("Down", 0x28)]
    [InlineData("Insert", 0x2D)]
    [InlineData("Delete", 0x2E)]
    public void WindowsVirtualKey_MatchesWin32Codes(string key, int vk) =>
        Assert.Equal((uint)vk, HotkeyGesture.WindowsVirtualKey(key));

    [Fact]
    public void EveryKnownKey_HasAWindowsVirtualKey()
    {
        foreach (var key in HotkeyGesture.KnownKeys) Assert.NotEqual(0u, HotkeyGesture.WindowsVirtualKey(key));
    }

    [Fact]
    public void WindowsModifiers_MatchWin32Flags()
    {
        // MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8 (RegisterHotKey).
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+Shift+Win+M", out var g));
        Assert.Equal(0xFu, (uint)g.Modifiers);
    }

    // ---- Touches OEM et opérateurs du pavé numérique ------------------------------------------------

    [Theory]
    [InlineData("Oem1", "Oem1")]
    [InlineData("OemSemicolon", "Oem1")]
    [InlineData("OemPlus", "OemPlus")]
    [InlineData("oemplus", "OemPlus")]
    [InlineData("OemComma", "OemComma")]
    [InlineData("OemMinus", "OemMinus")]
    [InlineData("OemPeriod", "OemPeriod")]
    [InlineData("Oem2", "Oem2")]
    [InlineData("OemQuestion", "Oem2")]
    [InlineData("Oem3", "Oem3")]
    [InlineData("OemTilde", "Oem3")]
    [InlineData("Oem4", "Oem4")]
    [InlineData("OemOpenBrackets", "Oem4")]
    [InlineData("Oem5", "Oem5")]
    [InlineData("OemPipe", "Oem5")]
    [InlineData("Oem6", "Oem6")]
    [InlineData("OemCloseBrackets", "Oem6")]
    [InlineData("Oem7", "Oem7")]
    [InlineData("OemQuotes", "Oem7")]
    [InlineData("Oem8", "Oem8")]
    [InlineData("Oem102", "Oem102")]
    [InlineData("OemBackslash", "Oem102")]
    [InlineData("Add", "Add")]
    [InlineData("Subtract", "Subtract")]
    [InlineData("Multiply", "Multiply")]
    [InlineData("Divide", "Divide")]
    [InlineData("Decimal", "Decimal")]
    public void NormalizeKey_AcceptsOemAndNumpadOperatorNames(string name, string expected) =>
        Assert.Equal(expected, HotkeyGesture.NormalizeKey(name));

    [Theory]
    [InlineData("Oem1", 0xBA)]
    [InlineData("OemPlus", 0xBB)]
    [InlineData("OemComma", 0xBC)]
    [InlineData("OemMinus", 0xBD)]
    [InlineData("OemPeriod", 0xBE)]
    [InlineData("Oem2", 0xBF)]
    [InlineData("Oem3", 0xC0)]
    [InlineData("Oem4", 0xDB)]
    [InlineData("Oem5", 0xDC)]
    [InlineData("Oem6", 0xDD)]
    [InlineData("Oem7", 0xDE)]
    [InlineData("Oem8", 0xDF)]
    [InlineData("Oem102", 0xE2)]
    [InlineData("Multiply", 0x6A)]
    [InlineData("Add", 0x6B)]
    [InlineData("Subtract", 0x6D)]
    [InlineData("Decimal", 0x6E)]
    [InlineData("Divide", 0x6F)]
    public void WindowsVirtualKey_OemAndNumpadOperators(string key, int vk) =>
        Assert.Equal((uint)vk, HotkeyGesture.WindowsVirtualKey(key));

    [Theory]
    [InlineData("Ctrl+Alt+OemPlus", "Ctrl+Alt+OemPlus")]
    [InlineData("ctrl+alt+oemsemicolon", "Ctrl+Alt+Oem1")]
    [InlineData("Ctrl+Shift+OemComma", "Ctrl+Shift+OemComma")]
    [InlineData("Alt+Add", "Alt+Add")]
    [InlineData("Ctrl+Subtract", "Ctrl+Subtract")]
    public void TryParse_AcceptsOemAndNumpadOperatorGestures(string text, string canonical)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(canonical, gesture.ToString());
    }

    [Theory]
    [InlineData("Shift+OemPlus")]   // touches de caractère : Maj seule bloquerait la saisie du caractère
    [InlineData("Shift+OemMinus")]
    [InlineData("Shift+Add")]
    [InlineData("Shift+Decimal")]
    public void TryParse_CharacterOemKeysWithShiftOnly_AreRejected(string text) =>
        Assert.False(HotkeyGesture.TryParse(text, out _));
}
