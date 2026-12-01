using System.Runtime.CompilerServices;
using Microsoft.Extensions.Time.Testing;
using Polyglotte.Core.Gemini;
using Polyglotte.Core.Lanes;

namespace Polyglotte.Core.Tests.Lanes;

public class TranslationLaneUnobservedTests
{
    private const string Marker = "connexion interrompue (test non observé)";

    /// <summary>Session dont ConnectAsync ignore l'annulation et n'échoue que sur demande (comme une session libérée en plein connect).</summary>
    private sealed class LateFailingSession : ILiveSession
    {
        private readonly TaskCompletionSource _connect = new();

        public void Fail() => _connect.TrySetException(new GeminiConnectException(Marker, false));

        public Task ConnectAsync(GeminiSetup setup, CancellationToken ct) => _connect.Task;
        public Task SendAudioAsync(ReadOnlyMemory<byte> pcm16k, CancellationToken ct) => Task.CompletedTask;
        public Task SendAudioStreamEndAsync(CancellationToken ct) => Task.CompletedTask;
        public event Action<ServerEvent>? EventReceived { add { } remove { } }
        public event Action<string>? Closed { add { } remove { } }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // NoInlining : aucun local (lane, session, tâche) ne reste enraciné dans la pile de l'appelant.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task ConnectDisableThenFailAsync(bool dispose)
    {
        var session = new LateFailingSession();
        var lane = new TranslationLane(
            LaneId.Outbound,
            LaneOptions.Default(new GeminiSetup("model", "en", true, "glossaire")),
            () => session,
            new FakeTimeProvider());
        await lane.EnableAsync().WaitAsync(TimeSpan.FromSeconds(5));
        lane.SubmitSpeech(new byte[3200]);
        await lane.WhenIdleForTestsAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(LaneState.Connecting, lane.State);

        if (dispose) await lane.DisposeAsync();
        else await lane.DisableAsync().WaitAsync(TimeSpan.FromSeconds(5));

        session.Fail(); // la connexion échoue APRÈS la désactivation : le résultat est abandonné
        if (!dispose) await lane.DisposeAsync();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CollectGarbage()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectFaultingAfterDisableOrDispose_IsObserved(bool dispose)
    {
        var unobserved = new List<Exception>();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            lock (unobserved) unobserved.AddRange(e.Exception.Flatten().InnerExceptions);
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            await ConnectDisableThenFailAsync(dispose);
            CollectGarbage();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }

        lock (unobserved) Assert.DoesNotContain(unobserved, e => e.Message == Marker);
    }

    [Fact]
    public async Task Forget_ObservesFaultAndReportsIt()
    {
        var seen = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task.FromException(new InvalidOperationException("boom")).Forget(seen.SetResult);
        Assert.Equal("boom", (await seen.Task.WaitAsync(TimeSpan.FromSeconds(5))).Message);
    }
}
