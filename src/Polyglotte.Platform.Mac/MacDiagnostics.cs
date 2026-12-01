namespace Polyglotte.Platform.Mac;

/// <summary>
/// Avertissements des services macOS (fuites délibérées de contexte natif, erreurs de Core Audio…), en français.
/// L'appli les consigne dans son journal ; l'autotest les affiche.
/// </summary>
public static class MacDiagnostics
{
    /// <summary>Levé sur n'importe quel thread ; un gestionnaire ne doit ni bloquer ni lever.</summary>
    public static event Action<string>? Warning;

    internal static void Warn(string message)
    {
        try { Warning?.Invoke(message); }
        catch { /* gestionnaire abonné */ }
    }
}
