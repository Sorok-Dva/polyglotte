using Polyglotte.Core.Setup;

namespace Polyglotte.Core.Tests.Setup;

public class WizardFlowTests
{
    private static WizardFlow Ready() => new() { HasKey = true, KeyRefused = false, CableFound = true, MicChosen = true, HeadsetChosen = true };

    [Fact]
    public void StartsOnApiKey_CannotGoBack()
    {
        var f = new WizardFlow();
        Assert.Equal(WizardStep.ApiKey, f.Step);
        Assert.False(f.CanGoBack);
        Assert.False(f.IsLast);
        Assert.False(f.GoBack());
    }

    [Fact]
    public void ApiKey_RequiresKey_NotRefused()
    {
        var f = new WizardFlow();
        Assert.False(f.CanGoNext);
        f.HasKey = true;
        Assert.True(f.CanGoNext);
        f.KeyRefused = true;
        Assert.False(f.CanGoNext);
        Assert.False(f.GoNext());
        Assert.Equal(WizardStep.ApiKey, f.Step);
    }

    [Fact]
    public void Cable_RequiresCable()
    {
        var f = Ready();
        f.CableFound = false;
        Assert.True(f.GoNext());
        Assert.Equal(WizardStep.Cable, f.Step);
        Assert.False(f.CanGoNext);
        f.CableFound = true;
        Assert.True(f.GoNext());
        Assert.Equal(WizardStep.Devices, f.Step);
    }

    [Fact]
    public void Devices_RequireMicAndHeadset()
    {
        var f = Ready();
        f.GoNext();
        f.GoNext();
        f.MicChosen = false;
        Assert.False(f.CanGoNext);
        f.MicChosen = true;
        f.HeadsetChosen = false;
        Assert.False(f.CanGoNext);
        f.HeadsetChosen = true;
        Assert.True(f.GoNext());
        Assert.Equal(WizardStep.Test, f.Step);
    }

    [Fact]
    public void Test_IsOptional_ThenDiscordIsLast()
    {
        var f = Ready();
        for (var i = 0; i < 3; i++) Assert.True(f.GoNext());
        Assert.Equal(WizardStep.Test, f.Step);
        Assert.True(f.CanGoNext);
        Assert.True(f.GoNext());
        Assert.Equal(WizardStep.Discord, f.Step);
        Assert.True(f.IsLast);
        Assert.False(f.CanGoNext);
        Assert.False(f.GoNext());
        Assert.True(f.CanFinish);
    }

    [Fact]
    public void GoBack_StepsBack()
    {
        var f = Ready();
        f.GoNext();
        f.GoNext();
        Assert.True(f.CanGoBack);
        Assert.True(f.GoBack());
        Assert.Equal(WizardStep.Cable, f.Step);
    }

    [Fact]
    public void CanFinish_OnlyOnLastStep_AndOnlyIfPrerequisitesStillHold()
    {
        var f = Ready();
        Assert.False(f.CanFinish);
        for (var i = 0; i < 4; i++) f.GoNext();
        f.CableFound = false; // CABLE désinstallé entre-temps
        Assert.False(f.CanFinish);
    }

    [Fact]
    public void IndexAndCount()
    {
        var f = Ready();
        Assert.Equal(5, WizardFlow.StepCount);
        Assert.Equal(0, f.Index);
        f.GoNext();
        Assert.Equal(1, f.Index);
    }
}

public class WizardProgressTests
{
    [Fact]
    public void Progress_MarksDoneCurrentAndTodo()
    {
        Assert.Equal(
            [WizardStepMark.Done, WizardStepMark.Current, WizardStepMark.Todo, WizardStepMark.Todo, WizardStepMark.Todo],
            WizardFlow.Progress(WizardStep.Cable));
        Assert.Equal(WizardFlow.StepCount, WizardFlow.Progress(WizardStep.ApiKey).Count);
        Assert.Equal(WizardStepMark.Current, WizardFlow.Progress(WizardStep.ApiKey)[0]);
        Assert.All(WizardFlow.Progress(WizardStep.Discord).Take(4), m => Assert.Equal(WizardStepMark.Done, m));
        Assert.Equal(WizardStepMark.Current, WizardFlow.Progress(WizardStep.Discord)[4]);
    }
}
