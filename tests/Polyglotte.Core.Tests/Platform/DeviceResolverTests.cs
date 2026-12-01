using Polyglotte.Core.Platform;

namespace Polyglotte.Core.Tests.Platform;

public class DeviceResolverTests
{
    private static readonly AudioDeviceInfo[] Devices =
    [
        new("m1", "Microphone (USB Headset)", true),
        new("cableout", "CABLE Output (VB-Audio Virtual Cable)", true),
        new("r1", "Haut-parleurs (USB Headset)", false),
        new("c16", "CABLE In 16 Ch (VB-Audio Virtual Cable)", false),
        new("c1", "Haut-parleurs (VB-Audio Virtual Cable)", false),
    ];

    [Fact]
    public void Resolve_IdChanged_FallsBackToName()
    {
        var d = DeviceResolver.Resolve("old", "haut-parleurs (usb headset)", false, Devices);
        Assert.Equal("r1", d?.Id);
    }

    [Fact]
    public void Resolve_IdMatchFirst_AndDirectionFiltered_AndNull()
    {
        Assert.Equal("m1", DeviceResolver.Resolve("m1", "autre", true, Devices)?.Id);
        Assert.Null(DeviceResolver.Resolve("m1", null, false, Devices));
        Assert.Null(DeviceResolver.Resolve("zz", "zz", true, Devices));
        Assert.Null(DeviceResolver.Resolve(null, null, true, Devices));
    }

    [Fact]
    public void FindCableInput_SkipsSixteenChannels()
    {
        Assert.Equal("c1", DeviceResolver.FindCableInput(Devices)?.Id);
        Assert.Equal("e", DeviceResolver.FindCableInput([new("e", "CABLE Input (VB-Audio Virtual Cable)", false)])?.Id);
        Assert.Null(DeviceResolver.FindCableInput([Devices[1], Devices[3]]));
    }

    [Fact]
    public void FindCableInput_RealNames_PrefersCableInputOverSixteenCh()
    {
        AudioDeviceInfo[] real =
        [
            new("a", "CABLE In 16ch (VB-Audio Virtual Cable)", false),
            new("b", "CABLE Input (VB-Audio Virtual Cable)", false),
        ];
        Assert.Equal("b", DeviceResolver.FindCableInput(real)?.Id);
        Assert.Null(DeviceResolver.FindCableInput([real[0]]));
    }

    [Fact]
    public void FindPreferred_MicAndHeadset_ByHint()
    {
        Assert.Equal("m1", DeviceResolver.FindPreferredMic(Devices, "usb headset")?.Id);
        Assert.Equal("r1", DeviceResolver.FindPreferredHeadset(Devices, " USB Headset ")?.Id);
        Assert.Null(DeviceResolver.FindPreferredMic([Devices[2]], "USB Headset"));
        Assert.Null(DeviceResolver.FindPreferredMic(Devices, "Studio"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FindPreferred_WithoutHint_FindsNothing(string? hint)
    {
        Assert.Null(DeviceResolver.FindPreferredMic(Devices, hint));
        Assert.Null(DeviceResolver.FindPreferredHeadset(Devices, hint));
    }

    // ---- macOS : BlackHole -------------------------------------------------------------------

    private static readonly AudioDeviceInfo[] MacDevices =
    [
        new("BuiltInMicrophoneDevice", "Micro MacBook Pro", true),
        new("BlackHole2ch_UID", "BlackHole 2ch", true),
        new("BuiltInSpeakerDevice", "Haut-parleurs MacBook Pro", false),
        new("BlackHole16ch_UID", "BlackHole 16ch", false),
        new("BlackHole2ch_UID", "BlackHole 2ch", false),
    ];

    [Fact]
    public void FindCableInput_Mac_PrefersBlackHole2ch()
    {
        var cable = DeviceResolver.FindCableInput(MacDevices);
        Assert.Equal("BlackHole2ch_UID", cable?.Id);
        Assert.False(cable!.IsCapture);
    }

    [Fact]
    public void FindCableInput_Mac_FallsBackToAnyBlackHoleOutput()
    {
        Assert.Equal("BlackHole16ch_UID", DeviceResolver.FindCableInput([MacDevices[2], MacDevices[3]])?.Id);
        Assert.Null(DeviceResolver.FindCableInput([MacDevices[0], MacDevices[1], MacDevices[2]])); // entrée seulement
    }

    [Fact]
    public void FindCableInput_VbCablePreferredOverBlackHole()
    {
        AudioDeviceInfo[] both = [MacDevices[4], new("vb", "CABLE Input (VB-Audio Virtual Cable)", false)];
        Assert.Equal("vb", DeviceResolver.FindCableInput(both)?.Id);
    }

    [Theory]
    [InlineData("BlackHole 2ch", true)]
    [InlineData("BlackHole 16ch", true)]
    [InlineData("blackhole 64ch", true)]
    [InlineData("Haut-parleurs MacBook Pro", false)]
    [InlineData("Micro MacBook Pro", false)]
    public void IsVirtualCable_RecognisesBlackHole(string name, bool expected) =>
        Assert.Equal(expected, DeviceResolver.IsVirtualCable(name));

    // ---- Agrégats contenant le câble ----------------------------------------------------------

    private static readonly AudioDeviceInfo MultiOutputWithBlackHole =
        new("~:AMS2_StackedOutput:0", "Périphérique à sortie multiple", false)
        {
            IsAggregate = true,
            SubDeviceNames = ["Haut-parleurs MacBook Pro", "BlackHole 2ch"],
        };

    private static readonly AudioDeviceInfo AggregateWithoutCable =
        new("agg", "Agrégat casque", false) { IsAggregate = true, SubDeviceNames = ["AirPods Pro", "Haut-parleurs MacBook Pro"] };

    [Fact]
    public void IsVirtualCable_AggregateContainingTheCable_IsACable()
    {
        Assert.True(DeviceResolver.IsVirtualCable(MultiOutputWithBlackHole));
        Assert.False(DeviceResolver.IsVirtualCable(AggregateWithoutCable));
        Assert.True(DeviceResolver.IsVirtualCable(new AudioDeviceInfo("x", "BlackHole 2ch", false)));
        Assert.False(DeviceResolver.IsVirtualCable(new AudioDeviceInfo("x", "Haut-parleurs MacBook Pro", false)));
        Assert.True(DeviceResolver.IsVirtualCable(
            new AudioDeviceInfo("w", "Agrégat", false) { IsAggregate = true, SubDeviceNames = ["CABLE Input (VB-Audio Virtual Cable)"] }));
    }

    [Fact]
    public void FindCableInput_NeverPicksAnAggregateByItsSubDevices()
    {
        // L'agrégat n'est pas le câble : Discord lit BlackHole lui-même.
        Assert.Null(DeviceResolver.FindCableInput([MultiOutputWithBlackHole]));
        Assert.Equal("BlackHole2ch_UID", DeviceResolver.FindCableInput([MultiOutputWithBlackHole, MacDevices[4]])?.Id);
    }

    // ---- Agrégats au contenu inconnu : jamais sûrs pour les sons, le casque ni le doublage -----------

    private static readonly AudioDeviceInfo AggregateWithUnknownContent =
        new("agg-empty", "Agrégat", false) { IsAggregate = true };

    private static readonly AudioDeviceInfo AggregateWithUnknownNestedContent =
        new("agg-outer", "Agrégat externe", false)
        {
            IsAggregate = true,
            SubDeviceNames = ["Agrégat", "Haut-parleurs MacBook Pro"],
            SubDevicesUnknown = true,
        };

    [Fact]
    public void IsSafeForSounds_OrdinaryOutputAndKnownAggregateWithoutCable_AreSafe()
    {
        Assert.True(DeviceResolver.IsSafeForSounds(new AudioDeviceInfo("r1", "Haut-parleurs (USB Headset)", false)));
        Assert.True(DeviceResolver.IsSafeForSounds(AggregateWithoutCable));
    }

    [Fact]
    public void IsSafeForSounds_CableAndAggregatesContainingIt_AreNotSafe()
    {
        Assert.False(DeviceResolver.IsSafeForSounds(new AudioDeviceInfo("c1", "CABLE Input (VB-Audio Virtual Cable)", false)));
        Assert.False(DeviceResolver.IsSafeForSounds(new AudioDeviceInfo("bh", "BlackHole 2ch", false)));
        Assert.False(DeviceResolver.IsSafeForSounds(MultiOutputWithBlackHole));
    }

    [Fact]
    public void IsSafeForSounds_AggregateWhoseContentIsUnknown_IsNotSafe()
    {
        // La requête des sous-périphériques a échoué ou n'a rien rendu : il contient peut-être BlackHole.
        Assert.False(DeviceResolver.IsSafeForSounds(AggregateWithUnknownContent));
        Assert.False(DeviceResolver.IsSafeForSounds(AggregateWithUnknownNestedContent));
    }

    [Fact]
    public void IsVirtualCable_AggregateWhoseContentIsUnknown_IsNotACable()
    {
        // Le choix du micro n'est pas concerné : seul un câble (avéré) y est exclu.
        Assert.False(DeviceResolver.IsVirtualCable(AggregateWithUnknownContent));
        Assert.False(DeviceResolver.IsVirtualCable(AggregateWithUnknownNestedContent));
    }
}
