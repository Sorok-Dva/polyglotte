using System.IO;
using Polyglotte.App.Logging;
using Polyglotte.Core.Config;

namespace Polyglotte.App.Services;

/// <summary>
/// Paramètres courants (settings.json du dossier des paramètres du système) : chaque modification est enregistrée aussitôt.
/// Un échec d'enregistrement est journalisé et exposé ; on ne suppose jamais qu'il a réussi. Thread-safe.
/// </summary>
public sealed class SettingsService
{
    public const string FileName = "settings.json";

    private readonly object _gate = new();
    private readonly SettingsStore _store;
    private AppSettings _current;

    public SettingsService(string path)
    {
        _store = new SettingsStore(path);
        _current = _store.Load();
        if (_store.LastLoadError is { } error) Log.Warn("Paramètres : {Error}", error);
        Log.Info("Paramètres chargés : {Settings}", _current);
    }

    public AppSettings Current { get { lock (_gate) return _current; } }

    /// <summary>Message (français) du dernier échec de lecture, sinon null.</summary>
    public string? LoadError => _store.LastLoadError;

    /// <summary>Vrai si le dernier enregistrement a échoué (ou a été bloqué).</summary>
    public bool LastSaveFailed { get; private set; }

    /// <summary>Applique la modification en mémoire puis l'enregistre ; faux si l'enregistrement a échoué.</summary>
    public bool Update(Func<AppSettings, AppSettings> change)
    {
        lock (_gate)
        {
            _current = change(_current);
            var ok = _store.Save(_current);
            LastSaveFailed = !ok;
            if (!ok)
                Log.Warn("Paramètres non enregistrés ({Reason})", _store.SaveBlocked ? "fichier illisible au démarrage, écriture bloquée" : "erreur d'écriture");
            return ok;
        }
    }
}
