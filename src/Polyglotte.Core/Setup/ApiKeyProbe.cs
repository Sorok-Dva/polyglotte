using Polyglotte.Core.Gemini;

namespace Polyglotte.Core.Setup;

public enum KeyTestResult { Ok, Refused, Unreachable }

/// <summary>Teste une clé API : ouvre une session, attend <c>SetupComplete</c>, puis la ferme aussitôt.</summary>
public static class ApiKeyProbe
{
    /// <summary>Ne lève que si <paramref name="ct"/> est annulé ; la session est toujours fermée.</summary>
    public static async Task<KeyTestResult> TestAsync(Func<ILiveSession> sessionFactory, GeminiSetup setup, CancellationToken ct)
    {
        ILiveSession? session = null;
        try
        {
            session = sessionFactory();
            await session.ConnectAsync(setup, ct).ConfigureAwait(false);
            return KeyTestResult.Ok;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (GeminiConnectException e) when (e.IsAuthError) { return KeyTestResult.Refused; }
        catch (Exception) { return KeyTestResult.Unreachable; }
        finally
        {
            if (session is not null)
                try { await session.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
        }
    }
}
