using System.Runtime.InteropServices;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// Autorisation du micro (TCC). Une seule demande à la fois : les appels simultanés partagent la même réponse. Le
/// rappel natif n'a pas de contexte (état statique) : rien à garder en vie. L'appli ne l'attend jamais
/// (<see cref="RequestAsync"/>) : elle ouvre le micro quand la réponse arrive. Seul l'autotest (console) attend
/// (<see cref="Ensure"/>).
/// </summary>
internal static unsafe class MicPermission
{
    /// <summary>Délai laissé à l'utilisateur pour répondre, dans l'autotest.</summary>
    public static readonly TimeSpan PromptTimeout = TimeSpan.FromSeconds(60);

    private static readonly object Gate = new();
    private static TaskCompletionSource<int>? _pending;

    /// <summary>État actuel (PA_PERMISSION_*), sans demande.</summary>
    public static int Status() => PaNative.MicPermissionStatus();

    /// <summary>
    /// Lance la demande de macOS si aucune n'est en cours, sans attendre. La tâche se termine avec la réponse
    /// (PA_PERMISSION_*) sur un thread du pool ; <paramref name="started"/> est vrai pour l'appel qui l'a lancée.
    /// </summary>
    public static Task<int> RequestAsync(out bool started)
    {
        TaskCompletionSource<int> pending;
        started = false;
        lock (Gate)
        {
            if (_pending is null)
            {
                _pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                started = true;
            }
            pending = _pending;
        }
        // Hors verrou : le rappel peut arriver aussitôt, sur ce thread, si la réponse est déjà connue.
        if (started) PaNative.MicRequestPermission(&OnResult, IntPtr.Zero);
        return pending.Task;
    }

    /// <summary>
    /// Autotest seulement (bloquant) : vérifie l'autorisation, en la demandant et en attendant la réponse si besoin.
    /// Lève <see cref="AudioPermissionDeniedException"/> si elle est refusée ou sans réponse à temps.
    /// </summary>
    public static void Ensure()
    {
        var status = Status();
        if (status == PaNative.PermissionUnknown)
        {
            var request = RequestAsync(out _);
            status = request.Wait(PromptTimeout) ? request.Result : PaNative.PermissionUnknown;
        }
        if (status == PaNative.PermissionAuthorized) return;
        throw status == PaNative.PermissionDenied ? Denied() : Pending();
    }

    public static AudioPermissionDeniedException Denied() => new(PlatformProblemKeys.MicPermissionDenied,
        "Accès au micro refusé (Réglages Système › Confidentialité et sécurité › Micro).");

    public static AudioPermissionDeniedException Pending() => new(PlatformProblemKeys.MicPermissionPending,
        "Accès au micro demandé : en attente de la réponse à la fenêtre de macOS.");

    [UnmanagedCallersOnly]
    private static void OnResult(IntPtr ctx, int status)
    {
        try
        {
            TaskCompletionSource<int>? pending;
            lock (Gate)
            {
                pending = _pending;
                _pending = null;
            }
            pending?.TrySetResult(status); // suites exécutées sur le pool (RunContinuationsAsynchronously)
        }
        catch
        {
            // Rien ne doit traverser la frontière native.
        }
    }
}
