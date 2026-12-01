namespace Polyglotte.Core;

public static class TaskExtensions
{
    /// <summary>
    /// Tâche lancée sans attente : son échec est toujours observé (donc jamais de UnobservedTaskException)
    /// et transmis à <paramref name="log"/> s'il est fourni. Le journal ne doit pas lever.
    /// </summary>
    public static void Forget(this Task task, Action<Exception>? log = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        task.ContinueWith(
            static (t, state) =>
            {
                var error = t.Exception!.InnerException ?? t.Exception;
                try { ((Action<Exception>?)state)?.Invoke(error); }
                catch (Exception) { /* le journal ne doit jamais faire échouer l'observation */ }
            },
            log,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
