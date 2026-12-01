namespace Polyglotte.Platform.Windows;

/// <summary>
/// Avertissements des services Windows (tâches de fond en échec…), en français. L'appli les consigne dans son journal.
/// </summary>
public static class WindowsDiagnostics
{
    /// <summary>Levé sur n'importe quel thread ; un gestionnaire ne doit ni bloquer ni lever.</summary>
    public static event Action<string>? Warning;

    internal static void Warn(string message)
    {
        try { Warning?.Invoke(message); }
        catch { /* gestionnaire abonné */ }
    }

    /// <summary>Observateur d'échec pour <see cref="Polyglotte.Core.TaskExtensions.Forget"/>.</summary>
    internal static Action<Exception> Failed(string what) =>
        ex => Warn($"{what} : {ex.GetType().Name} : {ex.Message}");
}
