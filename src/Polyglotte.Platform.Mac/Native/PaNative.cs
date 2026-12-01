using System.Runtime.InteropServices;

namespace Polyglotte.Platform.Mac.Native;

/// <summary>
/// P/Invoke vers libPolyglotteAudioMac.dylib (ABI C v4, documentée dans
/// native/macos/PolyglotteAudioMac/include/polyglotte_audio.h, qui fait foi). Appeler <see cref="PaLibrary.EnsureLoaded"/>
/// avant tout autre appel (résolution de la dylib, contrôle de la version).
/// </summary>
/// <remarks>
/// Rappels : méthodes statiques <c>[UnmanagedCallersOnly]</c> recevant un contexte (<see cref="CallbackContext"/>) ;
/// elles ne bloquent jamais, n'appellent jamais de fonction de fermeture et ne se synchronisent jamais avec le thread
/// de l'interface (envoi asynchrone seulement). Une fermeture n'est jamais appelée sous un verrou qu'un rappel attend.
/// </remarks>
internal static unsafe partial class PaNative
{
    public const string Library = "PolyglotteAudioMac";
    public const string FileName = "libPolyglotteAudioMac.dylib";
    public const int ExpectedAbiVersion = 4;

    // Codes d'erreur (PA_ERR_*) et résultat différé des fermetures.
    public const int Ok = 0;
    public const int ErrInvalidArg = -1;
    public const int ErrDeviceNotFound = -2;
    public const int ErrAudioUnit = -3;
    public const int ErrUnsupportedFormat = -4;
    public const int ErrPermissionDenied = -5;
    public const int ErrInternal = -6;
    public const int ErrCloseTimeout = -7;
    public const int CloseDeferred = 1;

    // État d'ouverture d'un tap (PA_TAP_*).
    public const int TapOk = 0;
    public const int TapNoProcess = 1;
    public const int TapPermissionDenied = 2;
    public const int TapUnsupportedOs = 3;
    public const int TapError = 4;

    // Options d'un tap (PA_TAP_OPTION_*) : Discord coupé tant que le tap existe.
    public const uint TapOptionMute = 0x1;

    // Événements (PA_EVENT_*).
    public const int EventDeviceLost = 1;
    public const int EventTapAttached = 2;
    public const int EventTapDetached = 3;
    public const int EventError = 4;
    public const int EventPermissionDenied = 5;

    // Autorisations (PA_PERMISSION_*).
    public const int PermissionUnknown = 0;
    public const int PermissionDenied = 1;
    public const int PermissionAuthorized = 2;

    /// <summary>errSecItemNotFound (Security.framework).</summary>
    public const int KeychainItemNotFound = -25300;

    // ---- Général -----------------------------------------------------------------------------

    [LibraryImport(Library, EntryPoint = "pa_abi_version")]
    public static partial int AbiVersion();

    [LibraryImport(Library, EntryPoint = "pa_free")]
    public static partial void Free(IntPtr pointer);

    [LibraryImport(Library, EntryPoint = "pa_last_error")]
    private static partial IntPtr LastErrorRaw();

    // ---- Périphériques -----------------------------------------------------------------------

    [LibraryImport(Library, EntryPoint = "pa_devices_json")]
    private static partial IntPtr DevicesJsonRaw();

    [LibraryImport(Library, EntryPoint = "pa_set_devices_changed_callback")]
    public static partial int SetDevicesChangedCallback(delegate* unmanaged<IntPtr, void> callback, IntPtr ctx);

    // ---- Micro -------------------------------------------------------------------------------

    [LibraryImport(Library, EntryPoint = "pa_mic_permission_status")]
    public static partial int MicPermissionStatus();

    [LibraryImport(Library, EntryPoint = "pa_mic_request_permission")]
    public static partial void MicRequestPermission(delegate* unmanaged<IntPtr, int, void> callback, IntPtr ctx);

    [LibraryImport(Library, EntryPoint = "pa_mic_open", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr MicOpen(
        string? uid, delegate* unmanaged<IntPtr, float*, int, int, double, void> callback,
        delegate* unmanaged<IntPtr, int, byte*, void> eventCallback, IntPtr ctx, out int error);

    [LibraryImport(Library, EntryPoint = "pa_mic_close")]
    public static partial int MicClose(IntPtr mic);

    // ---- Sortie ------------------------------------------------------------------------------

    [LibraryImport(Library, EntryPoint = "pa_out_open", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr OutOpen(
        string? uid, double sampleRate, int channels, delegate* unmanaged<IntPtr, float*, int, int, void> pull,
        delegate* unmanaged<IntPtr, int, byte*, void> eventCallback, IntPtr ctx, out int error);

    [LibraryImport(Library, EntryPoint = "pa_out_close")]
    public static partial int OutClose(IntPtr output);

    // ---- Capture d'une application (process tap) --------------------------------------------

    [LibraryImport(Library, EntryPoint = "pa_tap_permission_status")]
    public static partial int TapPermissionStatus();

    [LibraryImport(Library, EntryPoint = "pa_tap_open_bundle_prefix", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr TapOpenBundlePrefix(
        string prefix, delegate* unmanaged<IntPtr, float*, int, int, double, void> callback,
        delegate* unmanaged<IntPtr, int, byte*, void> eventCallback, IntPtr ctx, out int status);

    [LibraryImport(Library, EntryPoint = "pa_tap_open_bundle_prefix_ex", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr TapOpenBundlePrefixEx(
        string prefix, uint options, delegate* unmanaged<IntPtr, float*, int, int, double, void> callback,
        delegate* unmanaged<IntPtr, int, byte*, void> eventCallback, IntPtr ctx, out int status);

    [LibraryImport(Library, EntryPoint = "pa_tap_is_attached")]
    public static partial int TapIsAttached(IntPtr tap);

    [LibraryImport(Library, EntryPoint = "pa_tap_close")]
    public static partial int TapClose(IntPtr tap);

    [LibraryImport(Library, EntryPoint = "pa_tap_dry_run_json", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr TapDryRunJsonRaw(string prefix);

    // ---- Trousseau ---------------------------------------------------------------------------

    [LibraryImport(Library, EntryPoint = "pa_keychain_save", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int KeychainSave(string service, string account, string value);

    [LibraryImport(Library, EntryPoint = "pa_keychain_load", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr KeychainLoadRaw(string service, string account, out int status);

    [LibraryImport(Library, EntryPoint = "pa_keychain_delete", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int KeychainDelete(string service, string account);

    // ---- Raccourcis globaux (Carbon) ---------------------------------------------------------

    [LibraryImport(Library, EntryPoint = "pa_hotkey_register")]
    public static partial int HotkeyRegister(uint keyCode, uint modifiers, delegate* unmanaged<IntPtr, int, void> callback, IntPtr ctx);

    [LibraryImport(Library, EntryPoint = "pa_hotkey_unregister")]
    public static partial int HotkeyUnregister(int id);

    // ---- Aides -------------------------------------------------------------------------------

    /// <summary>Dernier message d'erreur du thread appelant, ou null.</summary>
    public static string? LastError() => TakeString(LastErrorRaw());

    /// <summary>Liste JSON des périphériques ("[]" si Core Audio échoue).</summary>
    public static string DevicesJson() => TakeString(DevicesJsonRaw()) ?? "[]";

    /// <summary>Diagnostic du tap (ne crée rien) : processus audio qui correspondent au préfixe.</summary>
    public static string? TapDryRunJson(string prefix) => TakeString(TapDryRunJsonRaw(prefix));

    /// <summary>Valeur du Trousseau, ou null ; <paramref name="status"/> : 0 trouvé, -25300 absent, autre : erreur.</summary>
    public static string? KeychainLoad(string service, string account, out int status) =>
        TakeString(KeychainLoadRaw(service, account, out status));

    /// <summary>Copie une chaîne UTF-8 renvoyée par la bibliothèque, puis la libère (pa_free).</summary>
    private static string? TakeString(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(pointer); }
        finally { Free(pointer); }
    }

    /// <summary>Message d'un événement natif (UTF-8, valable seulement pendant le rappel).</summary>
    public static string Message(byte* message) => message is null ? "" : Marshal.PtrToStringUTF8((IntPtr)message) ?? "";

    /// <summary>Texte d'un code PA_ERR_* pour les messages (français) des exceptions et des journaux.</summary>
    public static string Describe(int error, string? detail) =>
        (error switch
        {
            ErrInvalidArg => "argument invalide",
            ErrDeviceNotFound => "périphérique introuvable",
            ErrAudioUnit => "erreur de Core Audio",
            ErrUnsupportedFormat => "format non pris en charge",
            ErrPermissionDenied => "autorisation refusée",
            ErrInternal => "erreur interne",
            ErrCloseTimeout => "fermeture bloquée",
            _ => $"code {error}",
        }) + (string.IsNullOrWhiteSpace(detail) ? "" : $" ({detail})");
}
