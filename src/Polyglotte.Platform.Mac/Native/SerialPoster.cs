namespace Polyglotte.Platform.Mac.Native;

/// <summary>
/// Exécute des actions l'une après l'autre, dans l'ordre d'envoi, sur le pool de threads. Sert à sortir les événements
/// des files natives sans les bloquer ni les réordonner. <see cref="Post"/> ne bloque jamais (verrou très court).
/// </summary>
internal sealed class SerialPoster
{
    private readonly object _lock = new();
    private Task _tail = Task.CompletedTask;

    public void Post(Action action)
    {
        lock (_lock)
        {
            _tail = _tail.ContinueWith(static (_, state) =>
            {
                try { ((Action)state!)(); }
                catch (Exception e) { MacDiagnostics.Warn($"Événement : {e.Message}"); }
            }, action, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }
}
