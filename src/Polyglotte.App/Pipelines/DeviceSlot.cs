using Polyglotte.App.Logging;
using Polyglotte.Core.Platform;
using Polyglotte.Platform;

namespace Polyglotte.App.Pipelines;

/// <summary>
/// Un périphérique (micro, CABLE Input, casque) ouvert tant qu'il est présent, fermé quand il disparaît ou
/// signale une perte, rouvert au prochain <see cref="Reconcile"/> (changement de périphériques).
/// Thread-safe ; les ouvertures et fermetures se font sous verrou, jamais depuis un thread audio.
/// </summary>
internal sealed class DeviceSlot : IDisposable
{
    /// <summary>
    /// Ouvre la ressource sur le périphérique (identifiant) ; elle doit appeler <c>lost(ressource, message)</c> en cas
    /// de perte. Lève <see cref="AudioDeviceUnavailableException"/> si le périphérique n'est plus là.
    /// </summary>
    public delegate IDisposable Opener(string deviceId, Action<IDisposable, string> lost);

    private readonly string _role;
    private readonly string _missingKey;
    private readonly string _inaccessibleKey;
    private readonly Func<IReadOnlyList<AudioDeviceInfo>, AudioDeviceInfo?> _resolve;
    private readonly Opener _open;
    private readonly Action _onLost;
    private readonly object _gate = new();
    private IDisposable? _resource;
    private string? _openId;
    private bool _disposed;
    private volatile string? _status;

    /// <param name="role">Nom du rôle pour le journal (français).</param>
    /// <param name="missingKey">Clé de texte affichée quand le périphérique est absent.</param>
    /// <param name="inaccessibleKey">Clé de texte affichée quand il est présent mais ne s'ouvre pas.</param>
    /// <param name="onLost">Appelé (hors verrou) après une perte : le propriétaire planifie un nouveau <see cref="Reconcile"/>.</param>
    public DeviceSlot(
        string role, string missingKey, string inaccessibleKey,
        Func<IReadOnlyList<AudioDeviceInfo>, AudioDeviceInfo?> resolve, Opener open, Action onLost)
    {
        _onLost = onLost;
        _role = role;
        _missingKey = missingKey;
        _inaccessibleKey = inaccessibleKey;
        _resolve = resolve;
        _open = open;
    }

    /// <summary>Clé de texte du problème à afficher (micro introuvable…), ou null si le périphérique est ouvert.</summary>
    public string? Status => _status;

    public void Reconcile(IReadOnlyList<AudioDeviceInfo> devices)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var wanted = _resolve(devices);
            if (_resource is not null)
            {
                if (wanted is not null && wanted.Id == _openId) return;
                Log.Info("{Role} : périphérique retiré ou remplacé, fermeture", _role);
                CloseLocked();
            }
            if (wanted is null)
            {
                SetStatus(_missingKey);
                return;
            }
            try
            {
                _resource = _open(wanted.Id, OnLost);
                _openId = wanted.Id;
                SetStatus(null);
                Log.Info("{Role} ouvert : {Device}", _role, wanted.Name);
            }
            catch (AudioDeviceUnavailableException)
            {
                SetStatus(_missingKey);
            }
            catch (AudioPermissionDeniedException e)
            {
                // macOS : accès refusé ; le texte dit comment l'autoriser. Nouvel essai au prochain Reconcile.
                SetStatus(e.StatusKey);
                Log.Warn("{Role} : {Message}", _role, e.Message);
            }
            catch (Exception e)
            {
                SetStatus(_inaccessibleKey);
                Log.Error(e, "{Role} : ouverture de {Device} impossible", _role, wanted.Name);
            }
        }
    }

    // Levé sur un thread du pool (jamais sur le thread audio) : on peut y libérer la ressource.
    private void OnLost(IDisposable resource, string message)
    {
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(resource, _resource)) return;
            Log.Warn("{Role} perdu : {Message}", _role, message);
            CloseLocked();
            SetStatus(_missingKey);
        }
        _onLost();
    }

    private void SetStatus(string? statusKey)
    {
        if (_status != statusKey && statusKey == _missingKey) Log.Warn("{Role} introuvable", _role);
        _status = statusKey;
    }

    private void CloseLocked()
    {
        var resource = _resource; // libère aussi son périphérique
        _resource = null;
        _openId = null;
        try { resource?.Dispose(); } catch (Exception e) { Log.Warn("{Role} : fermeture : {Message}", _role, e.Message); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            CloseLocked();
            _disposed = true;
        }
    }
}
