using Polyglotte.Core.Gemini;
using Polyglotte.Core.Setup;
using Polyglotte.Core.Tests.Fakes;

namespace Polyglotte.Core.Tests.Setup;

public class ApiKeyProbeTests
{
    private static readonly GeminiSetup Setup = new(GeminiMessages.Model, "en", true);

    [Fact]
    public async Task SetupComplete_Ok_AndSessionClosed()
    {
        var session = new FakeLiveSession(FakeConnect.Succeed);
        var result = await ApiKeyProbe.TestAsync(() => session, Setup, CancellationToken.None);
        Assert.Equal(KeyTestResult.Ok, result);
        Assert.Same(Setup, session.Setup);
        Assert.True(session.IsDisposed);
    }

    [Fact]
    public async Task AuthError_Refused()
    {
        var session = new FakeLiveSession(FakeConnect.FailAuth);
        Assert.Equal(KeyTestResult.Refused, await ApiKeyProbe.TestAsync(() => session, Setup, CancellationToken.None));
        Assert.True(session.IsDisposed);
    }

    [Fact]
    public async Task OtherError_Unreachable()
    {
        var session = new FakeLiveSession(FakeConnect.Fail);
        Assert.Equal(KeyTestResult.Unreachable, await ApiKeyProbe.TestAsync(() => session, Setup, CancellationToken.None));
        Assert.True(session.IsDisposed);
    }

    [Fact]
    public async Task UnexpectedException_Unreachable()
    {
        var result = await ApiKeyProbe.TestAsync(() => throw new InvalidOperationException("boom"), Setup, CancellationToken.None);
        Assert.Equal(KeyTestResult.Unreachable, result);
    }

    [Fact]
    public async Task Cancelled_Throws_AndSessionClosed()
    {
        var session = new FakeLiveSession(FakeConnect.Manual);
        using var cts = new CancellationTokenSource();
        var task = ApiKeyProbe.TestAsync(() => session, Setup, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(session.IsDisposed);
    }
}
