using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Tests;

/// <summary>Durée de vie du contexte des rappels natifs (contrat de fermeture de la bibliothèque).</summary>
public class CallbackContextTests
{
    private sealed class Target;

    /// <summary>Avertissements de ce propriétaire seulement (MacDiagnostics est statique, les tests tournent en parallèle).</summary>
    private static List<string> CaptureWarnings(string owner, out Action stop)
    {
        var warnings = new List<string>();
        Action<string> handler = m => { if (m.StartsWith(owner, StringComparison.Ordinal)) lock (warnings) warnings.Add(m); };
        MacDiagnostics.Warning += handler;
        stop = () => MacDiagnostics.Warning -= handler;
        return warnings;
    }

    [Fact]
    public void Target_ResolvesTheObject_WhileAlive()
    {
        var target = new Target();
        var context = new CallbackContext(target, "test-target");
        Assert.Same(target, CallbackContext.Target<Target>(context.Pointer));
        Assert.Null(CallbackContext.Target<string>(context.Pointer)); // autre type : null, jamais d'exception
        Assert.Null(CallbackContext.Target<Target>(IntPtr.Zero));
        Assert.Equal(CallbackContext.Lifetime.Alive, context.State);
        context.Free();
    }

    [Fact]
    public void ClosedOk_FreesTheContext_OnlyForTheLastRegistration()
    {
        var context = new CallbackContext(new Target(), "test-ok");
        context.OnClosed(PaNative.Ok, lastRegistration: false);
        Assert.Equal(CallbackContext.Lifetime.Alive, context.State);
        context.OnClosed(PaNative.Ok);
        Assert.Equal(CallbackContext.Lifetime.Freed, context.State);
        context.Free(); // idempotent
        Assert.Equal(CallbackContext.Lifetime.Freed, context.State);
    }

    [Theory]
    [InlineData(PaNative.CloseDeferred)]
    [InlineData(PaNative.ErrCloseTimeout)]
    public void ClosedNotOk_KeepsTheContextForever_AndWarnsOnce(int result)
    {
        var owner = $"test-keep-{result}";
        var warnings = CaptureWarnings(owner, out var stop);
        try
        {
            var context = new CallbackContext(new Target(), owner);
            context.OnClosed(result);
            context.OnClosed(result);
            context.KeepForever("encore");
            Assert.Equal(CallbackContext.Lifetime.KeptForever, context.State);
            context.Free(); // un rappel peut encore tourner : jamais libéré
            Assert.Equal(CallbackContext.Lifetime.KeptForever, context.State);
            Assert.NotNull(CallbackContext.Target<Target>(context.Pointer));
            lock (warnings) Assert.Single(warnings);
        }
        finally
        {
            stop();
        }
    }

    [Fact]
    public void Freed_CannotBeKeptForeverAfterwards()
    {
        var context = new CallbackContext(new Target(), "test-freed");
        context.Free();
        context.KeepForever("trop tard");
        Assert.Equal(CallbackContext.Lifetime.Freed, context.State);
    }
}
