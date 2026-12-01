using System.Runtime.InteropServices;

namespace Polyglotte.Platform.Mac.Input;

/// <summary>
/// Disposition du clavier courante (Text Input Sources + UCKeyTranslate) : quelle touche physique (kVK_*) produit
/// chaque lettre. Carbon enregistre les raccourcis par position physique ; sans cette table, « Ctrl+Option+M » serait
/// la touche « , » d'un clavier AZERTY. Thread principal seulement (exigence de TIS). En cas d'échec, null : la table
/// ANSI (QWERTY) de <see cref="Core.Input.MacHotkeys"/> s'applique.
/// </summary>
internal static unsafe partial class KeyboardLayout
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const ushort KeyActionDisplay = 3; // kUCKeyActionDisplay
    private const uint NoDeadKeys = 1; // 1 << kUCKeyTranslateNoDeadKeysBit

    /// <summary>Lettre minuscule → code de touche, ou null si la disposition est illisible.</summary>
    public static Func<char, ushort?>? TryCreateLetterLookup()
    {
        try
        {
            var map = ReadLetters();
            return map.Count == 0 ? null : c => map.TryGetValue(c, out var code) ? code : null;
        }
        catch (Exception e)
        {
            MacDiagnostics.Warn($"Disposition du clavier illisible ({e.Message}) : raccourcis sur la disposition QWERTY.");
            return null;
        }
    }

    private static Dictionary<char, ushort> ReadLetters()
    {
        var result = new Dictionary<char, ushort>();
        var carbon = NativeLibrary.Load(Carbon);
        var propertyKey = Marshal.ReadIntPtr(NativeLibrary.GetExport(carbon, "kTISPropertyUnicodeKeyLayoutData"));
        var source = TISCopyCurrentKeyboardLayoutInputSource();
        if (source == IntPtr.Zero) return result;
        try
        {
            var data = TISGetInputSourceProperty(source, propertyKey); // non possédé
            if (data == IntPtr.Zero) return result;
            var layout = CFDataGetBytePtr(data);
            if (layout == IntPtr.Zero) return result;
            var keyboardType = (uint)LMGetKbdType();
            var chars = stackalloc char[4];
            for (ushort code = 0; code < 0x80; code++)
            {
                if (IsKeypadOrFunction(code)) continue;
                uint deadKeys = 0;
                nuint length = 0;
                var status = UCKeyTranslate(layout, code, KeyActionDisplay, 0, keyboardType, NoDeadKeys, &deadKeys, 4, &length, chars);
                if (status != 0 || length != 1) continue;
                var c = char.ToLowerInvariant(chars[0]);
                if (c is >= 'a' and <= 'z') result.TryAdd(c, code);
            }
        }
        finally
        {
            CFRelease(source);
        }
        return result;
    }

    /// <summary>Pavé numérique et touches de fonction : jamais retenus pour une lettre.</summary>
    private static bool IsKeypadOrFunction(ushort code) => code is >= 0x40 and <= 0x5C or >= 0x60;

    [LibraryImport(Carbon)]
    private static partial IntPtr TISCopyCurrentKeyboardLayoutInputSource();

    [LibraryImport(Carbon)]
    private static partial IntPtr TISGetInputSourceProperty(IntPtr source, IntPtr propertyKey);

    [LibraryImport(Carbon)]
    private static partial byte LMGetKbdType();

    [LibraryImport(Carbon)]
    private static partial int UCKeyTranslate(
        IntPtr keyLayout, ushort virtualKeyCode, ushort keyAction, uint modifierKeyState, uint keyboardType,
        uint keyTranslateOptions, uint* deadKeyState, nuint maxStringLength, nuint* actualStringLength, char* unicodeString);

    [LibraryImport(CoreFoundation)]
    private static partial IntPtr CFDataGetBytePtr(IntPtr data);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRelease(IntPtr cf);
}
