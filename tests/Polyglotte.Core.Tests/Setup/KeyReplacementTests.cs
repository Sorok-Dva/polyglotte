using Polyglotte.Core.Setup;

namespace Polyglotte.Core.Tests.Setup;

public class KeyReplacementTests
{
    [Fact]
    public void NoKey_Empty() =>
        Assert.Equal(KeyReplacementDecision.Empty, KeyReplacement.Decide(false, false, null, false));

    [Fact]
    public void Untested_MustTestFirst() =>
        Assert.Equal(KeyReplacementDecision.Test, KeyReplacement.Decide(true, false, null, false));

    [Fact]
    public void Testing_Wait() =>
        Assert.Equal(KeyReplacementDecision.Wait, KeyReplacement.Decide(true, true, KeyTestResult.Ok, true));

    [Fact]
    public void Ok_Accept() =>
        Assert.Equal(KeyReplacementDecision.Accept, KeyReplacement.Decide(true, false, KeyTestResult.Ok, false));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Refused_NeverAccepted(bool confirmed) =>
        Assert.Equal(KeyReplacementDecision.Refused, KeyReplacement.Decide(true, false, KeyTestResult.Refused, confirmed));

    [Fact]
    public void Unreachable_NeedsExplicitConfirmation()
    {
        Assert.Equal(KeyReplacementDecision.ConfirmUnreachable, KeyReplacement.Decide(true, false, KeyTestResult.Unreachable, false));
        Assert.Equal(KeyReplacementDecision.Accept, KeyReplacement.Decide(true, false, KeyTestResult.Unreachable, true));
    }

    [Fact]
    public void Confirmation_DoesNotSkipTheTest() =>
        Assert.Equal(KeyReplacementDecision.Test, KeyReplacement.Decide(true, false, null, true));
}
