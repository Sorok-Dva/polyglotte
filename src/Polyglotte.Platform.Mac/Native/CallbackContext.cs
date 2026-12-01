using System.Runtime.InteropServices;

namespace Polyglotte.Platform.Mac.Native;

/// <summary>
/// Contexte (<c>ctx</c>) des rappels natifs : GCHandle sur l'objet géré qui les reçoit. Il reste valide jusqu'à ce que
/// la fermeture de l'enregistrement renvoie PA_OK ; si elle renvoie PA_CLOSE_DEFERRED ou PA_ERR_CLOSE_TIMEOUT, un rappel
/// peut encore tourner : le GCHandle est volontairement gardé pour toujours (fuite délibérée, journalisée une fois).
/// </summary>
internal sealed class CallbackContext
{
    /// <summary>Vivant, libéré, ou gardé pour toujours (un rappel natif peut encore l'utiliser).</summary>
    public enum Lifetime { Alive = 0, Freed = 1, KeptForever = 2 }

    private readonly string _owner;
    private GCHandle _handle;
    private int _state; // 0 vivant, 1 libéré, 2 gardé pour toujours

    public CallbackContext(object target, string owner)
    {
        _owner = owner;
        _handle = GCHandle.Alloc(target);
        Pointer = GCHandle.ToIntPtr(_handle);
    }

    public IntPtr Pointer { get; }

    public Lifetime State => (Lifetime)Volatile.Read(ref _state);

    /// <summary>Objet ciblé par un rappel ; null si le contexte est invalide. Ne lève jamais.</summary>
    public static T? Target<T>(IntPtr ctx) where T : class
    {
        if (ctx == IntPtr.Zero) return null;
        try { return GCHandle.FromIntPtr(ctx).Target as T; }
        catch { return null; }
    }

    /// <summary>
    /// Résultat d'une fermeture : PA_OK libère le contexte si plus aucun enregistrement ne l'utilise
    /// (<paramref name="lastRegistration"/>) ; tout autre résultat le garde pour toujours.
    /// </summary>
    public void OnClosed(int closeResult, bool lastRegistration = true)
    {
        if (closeResult == PaNative.Ok)
        {
            if (lastRegistration) Free();
            return;
        }
        KeepForever(closeResult == PaNative.CloseDeferred
            ? "fermeture différée (depuis un rappel)"
            : $"fermeture bloquée ({SafeLastError() ?? "un rappel ne rend pas la main"})");
    }

    private static string? SafeLastError()
    {
        try { return PaNative.LastError(); }
        catch (Exception) { return null; } // bibliothèque indisponible : le message reste générique
    }

    /// <summary>Libère le contexte (aucun rappel ne peut plus l'utiliser). Sans effet s'il est gardé pour toujours.</summary>
    public void Free()
    {
        if (Interlocked.CompareExchange(ref _state, 1, 0) == 0) _handle.Free();
    }

    /// <summary>Garde le contexte pour toujours (un rappel natif peut encore l'utiliser).</summary>
    public void KeepForever(string reason)
    {
        if (Interlocked.CompareExchange(ref _state, 2, 0) == 0)
            MacDiagnostics.Warn($"{_owner} : {reason} ; contexte natif conservé volontairement (fuite).");
    }
}
