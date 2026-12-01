using Polyglotte.Core;
using System.Threading.Channels;
using Polyglotte.App.Logging;

namespace Polyglotte.App.Pipelines;

/// <summary>Exécute des actions une à une, dans l'ordre, sur un thread de fond (ex. sons : jamais sur l'interface).</summary>
internal sealed class SerialWorker : IDisposable
{
    private readonly Channel<Action> _queue = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });

    public SerialWorker() => Task.Run(RunAsync).Forget(ex => Log.Error(ex, "File de tâches de fond arrêtée"));

    public void Post(Action action) => _queue.Writer.TryWrite(action);

    private async Task RunAsync()
    {
        await foreach (var action in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { action(); }
            catch (Exception e) { Log.Error(e, "Tâche de fond en échec"); }
        }
    }

    public void Dispose() => _queue.Writer.TryComplete();
}
