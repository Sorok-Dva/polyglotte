using Polyglotte.Core.Platform;
using Polyglotte.Core.Setup;

namespace Polyglotte.Core.Tests.Setup;

public class DefaultDeviceCheckTests
{
    private static readonly AudioDeviceInfo Headset = new("r1", "Haut-parleurs (USB Headset)", false);
    private static readonly AudioDeviceInfo CableIn = new("c1", "Haut-parleurs (VB-Audio Virtual Cable)", false);
    private static readonly AudioDeviceInfo CableIn16 = new("c16", "CABLE In 16 Ch (VB-Audio Virtual Cable)", false);
    private static readonly AudioDeviceInfo Mic = new("m1", "Microphone (USB Headset)", true);
    private static readonly AudioDeviceInfo CableOut = new("co", "CABLE Output (VB-Audio Virtual Cable)", true);

    [Fact]
    public void NormalDefaults_NoProblem()
    {
        var r = DefaultDeviceCheck.Evaluate([Headset, Headset], [Mic, Mic]);
        Assert.False(r.OutputIsCable);
        Assert.False(r.InputIsCable);
        Assert.False(r.HasProblem);
    }

    [Fact]
    public void DefaultOutputIsCableInput_OnAnyRole()
    {
        var r = DefaultDeviceCheck.Evaluate([Headset, CableIn], [Mic]);
        Assert.True(r.OutputIsCable);
        Assert.False(r.InputIsCable);
        Assert.True(r.HasProblem);
        Assert.True(DefaultDeviceCheck.Evaluate([CableIn16], [Mic]).OutputIsCable);
    }

    [Fact]
    public void DefaultInputIsCableOutput()
    {
        var r = DefaultDeviceCheck.Evaluate([Headset], [CableOut, Mic]);
        Assert.False(r.OutputIsCable);
        Assert.True(r.InputIsCable);
        Assert.True(r.HasProblem);
    }

    [Fact]
    public void MissingDefaults_AreNotProblems()
    {
        var r = DefaultDeviceCheck.Evaluate([null, null], [null]);
        Assert.False(r.HasProblem);
    }

    [Theory]
    [InlineData("CABLE Input (VB-Audio Virtual Cable)")]
    [InlineData("Haut-parleurs (VB-Audio Virtual Cable)")] // nom réel de CABLE Input sur un Windows français
    [InlineData("CABLE In 16 Ch (VB-Audio Virtual Cable)")]
    [InlineData("cable input (vb-audio virtual cable)")]
    public void VbCableRender_Warns(string name) =>
        Assert.True(DefaultDeviceCheck.Evaluate([new AudioDeviceInfo("x", name, false)], []).OutputIsCable);

    [Theory]
    [InlineData("CABLE Output (VB-Audio Virtual Cable)")]
    [InlineData("Microphone (VB-Audio Virtual Cable)")]
    public void VbCableCapture_Warns(string name) =>
        Assert.True(DefaultDeviceCheck.Evaluate([], [new AudioDeviceInfo("x", name, true)]).InputIsCable);

    [Theory]
    [InlineData("VoiceMeeter Input (VB-Audio VoiceMeeter VAIO)")]
    [InlineData("VoiceMeeter Aux Input (VB-Audio VoiceMeeter AUX VAIO)")]
    [InlineData("Voicemeeter In 1 (VB-Audio Voicemeeter VAIO)")]
    [InlineData("Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)")]
    [InlineData("CABLE-A Input (VB-Audio Cable A)")]
    [InlineData("Haut-parleurs (USB Cable Adapter)")]
    public void OtherVirtualOrCableNamedRender_NoWarning(string name) =>
        Assert.False(DefaultDeviceCheck.Evaluate([new AudioDeviceInfo("x", name, false)], []).HasProblem);

    [Theory]
    [InlineData("VoiceMeeter Output (VB-Audio VoiceMeeter VAIO)")]
    [InlineData("Hi-Fi Cable Output (VB-Audio Hi-Fi Cable)")]
    [InlineData("Microphone (Cable USB)")]
    public void OtherVirtualOrCableNamedCapture_NoWarning(string name) =>
        Assert.False(DefaultDeviceCheck.Evaluate([], [new AudioDeviceInfo("x", name, true)]).HasProblem);

    [Theory]
    [InlineData("CABLE Input (VB-Audio Virtual Cable)", true)]
    [InlineData("Haut-parleurs (VB-Audio Virtual Cable)", true)]
    [InlineData("CABLE Output (VB-Audio Virtual Cable)", true)]
    [InlineData("Microphone (USB Headset)", false)]
    [InlineData("Haut-parleurs (Realtek(R) Audio)", false)]
    public void IsVirtualCable(string name, bool expected) =>
        Assert.Equal(expected, DeviceResolver.IsVirtualCable(name));

    [Theory]
    [InlineData("BlackHole 2ch")]
    [InlineData("BlackHole 16ch")]
    public void BlackHoleAsDefaultOutput_Warns(string name)
    {
        var r = DefaultDeviceCheck.Evaluate([new AudioDeviceInfo("bh", name, false)], [Mic]);
        Assert.True(r.OutputIsCable);
        Assert.False(r.InputIsCable);
    }

    [Fact]
    public void BlackHoleAsDefaultInput_Warns()
    {
        var r = DefaultDeviceCheck.Evaluate([Headset], [new AudioDeviceInfo("bh", "BlackHole 2ch", true)]);
        Assert.False(r.OutputIsCable);
        Assert.True(r.InputIsCable);
    }

    [Fact]
    public void MacBuiltInDefaults_NoWarning() =>
        Assert.False(DefaultDeviceCheck.Evaluate(
            [new AudioDeviceInfo("s", "Haut-parleurs MacBook Pro", false)], [new AudioDeviceInfo("m", "Micro MacBook Pro", true)]).HasProblem);

    [Fact]
    public void MultiOutputContainingBlackHoleAsDefaultOutput_Warns()
    {
        var multi = new AudioDeviceInfo("m", "Périphérique à sortie multiple", false)
        {
            IsAggregate = true,
            SubDeviceNames = ["Haut-parleurs MacBook Pro", "BlackHole 2ch"],
        };
        Assert.True(DefaultDeviceCheck.Evaluate([multi], [Mic]).OutputIsCable);
    }

    [Fact]
    public void AggregateInputContainingBlackHoleAsDefaultInput_Warns()
    {
        var agg = new AudioDeviceInfo("a", "Agrégat", true) { IsAggregate = true, SubDeviceNames = ["Micro MacBook Pro", "BlackHole 2ch"] };
        Assert.True(DefaultDeviceCheck.Evaluate([Headset], [agg]).InputIsCable);
    }

    [Fact]
    public void AggregateWithoutCable_NoWarning()
    {
        var agg = new AudioDeviceInfo("a", "Agrégat", false) { IsAggregate = true, SubDeviceNames = ["AirPods Pro"] };
        Assert.False(DefaultDeviceCheck.Evaluate([agg], [Mic]).HasProblem);
    }
}
