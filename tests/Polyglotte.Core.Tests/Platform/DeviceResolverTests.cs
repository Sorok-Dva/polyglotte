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

    // ---- Casque par défaut (aucun choix enregistré) ---------------------------------------------

    private static readonly AudioDeviceInfo UsbHeadset = new("headset", "Headphones (USB Headset)", false);
    private static readonly AudioDeviceInfo MixerSystem = new("mixer", "System (USB Mixer)", false);
    private static readonly AudioDeviceInfo CableIn = new("cable", "CABLE Input (VB-Audio Virtual Cable)", false);
    private static readonly AudioDeviceInfo[] Outputs = [MixerSystem, CableIn, UsbHeadset, new("mic", "Microphone (USB Headset)", true)];

    [Fact]
    public void DefaultHeadset_PrefersTheFirstSystemDefault_TheCommunicationsDeviceOnWindows()
    {
        // Windows : [communications, multimédia]. Ici le casque est le périphérique de communication.
        Assert.Equal("headset", DeviceResolver.DefaultHeadset(Outputs, [UsbHeadset, MixerSystem])?.Id);
        Assert.Equal("mixer", DeviceResolver.DefaultHeadset(Outputs, [MixerSystem, UsbHeadset])?.Id);
    }

    [Fact]
    public void DefaultHeadset_SkipsADefaultThatIsTheCable()
    {
        Assert.Equal("mixer", DeviceResolver.DefaultHeadset(Outputs, [CableIn, MixerSystem])?.Id);
        Assert.Equal("headset", DeviceResolver.DefaultHeadset(Outputs, [null, UsbHeadset])?.Id);
    }

    [Fact]
    public void DefaultHeadset_WithoutUsableDefault_TakesTheFirstOutputThatIsNotACable()
    {
        Assert.Equal("headset", DeviceResolver.DefaultHeadset([CableIn, UsbHeadset], [CableIn, null])?.Id);
        Assert.Equal("headset", DeviceResolver.DefaultHeadset([CableIn, UsbHeadset], [])?.Id);
        Assert.Null(DeviceResolver.DefaultHeadset([CableIn, Outputs[3]], [CableIn]));
    }

    [Fact]
    public void DefaultHeadset_IgnoresDefaultsAbsentFromTheListAndUnsafeAggregates()
    {
        // Un défaut que la liste ne contient pas (inactif, autre sens) n'est pas retenu.
        Assert.Equal("mixer", DeviceResolver.DefaultHeadset([MixerSystem], [UsbHeadset])?.Id);
        Assert.Null(DeviceResolver.DefaultHeadset([MultiOutputWithBlackHole, AggregateWithUnknownContent], [MultiOutputWithBlackHole]));
        // macOS : la sortie par défaut, si ce n'est pas le câble.
        Assert.Equal("BuiltInSpeakerDevice", DeviceResolver.DefaultHeadset(MacDevices, [MacDevices[4]])?.Id);
    }

    // ---- Sortie « Vers » : seulement le câble virtuel -------------------------------------------

    [Fact]
    public void IsCableOutput_OnlyVirtualCableRenderDevices()
    {
        Assert.True(DeviceResolver.IsCableOutput(CableIn));
        Assert.True(DeviceResolver.IsCableOutput(new("c16", "CABLE In 16 Ch (VB-Audio Virtual Cable)", false)));
        Assert.True(DeviceResolver.IsCableOutput(MacDevices[4]));
        Assert.True(DeviceResolver.IsCableOutput(MultiOutputWithBlackHole));
        Assert.False(DeviceResolver.IsCableOutput(UsbHeadset));
        Assert.False(DeviceResolver.IsCableOutput(MixerSystem));
        Assert.False(DeviceResolver.IsCableOutput(new("co", "CABLE Output (VB-Audio Virtual Cable)", true)));
    }

    [Fact]
    public void ChooseCable_SavedCable_IsKept()
    {
        var choice = DeviceResolver.ChooseCable("cable", "CABLE Input (VB-Audio Virtual Cable)", Outputs);
        Assert.Equal("cable", choice.Device?.Id);
        Assert.False(choice.SavedIsNotCable);
    }

    [Fact]
    public void ChooseCable_NothingSaved_FindsTheCable()
    {
        var choice = DeviceResolver.ChooseCable(null, null, Outputs);
        Assert.Equal("cable", choice.Device?.Id);
        Assert.False(choice.SavedIsNotCable);
    }

    [Fact]
    public void ChooseCable_SavedHeadset_IsIgnoredForTheCable()
    {
        var present = DeviceResolver.ChooseCable("headset", "Headphones (USB Headset)", Outputs);
        Assert.Equal("cable", present.Device?.Id);
        Assert.True(present.SavedIsNotCable);

    }

    [Fact]
    public void ChooseCable_SavedChoiceAbsent_StaysMissing_EvenIfItsNameIsNotACable()
    {
        // Absent : on ne sait rien de sûr (un agrégat macOS contenant BlackHole a un nom quelconque) : jamais oublié.
        var absent = DeviceResolver.ChooseCable("gone", "Headphones (USB Headset)", [CableIn]);
        Assert.Null(absent.Device);
        Assert.False(absent.SavedIsNotCable);

        var aggregate = DeviceResolver.ChooseCable(MultiOutputWithBlackHole.Id, MultiOutputWithBlackHole.Name, [MacDevices[4]]);
        Assert.Null(aggregate.Device);
        Assert.False(aggregate.SavedIsNotCable);
    }

    [Fact]
    public void ChooseCable_SavedAggregateContainingTheCable_IsKept()
    {
        var choice = DeviceResolver.ChooseCable(MultiOutputWithBlackHole.Id, MultiOutputWithBlackHole.Name, [MacDevices[4], MultiOutputWithBlackHole]);
        Assert.Equal(MultiOutputWithBlackHole.Id, choice.Device?.Id);
        Assert.False(choice.SavedIsNotCable);
    }

    [Fact]
    public void ChooseCable_SavedAggregateWithUnknownContent_IsNotForgotten()
    {
        // Contenu inconnu : la voix traduite part dans le câble trouvé (comme avant), mais le choix est gardé, sans alerte.
        var choice = DeviceResolver.ChooseCable(AggregateWithUnknownContent.Id, AggregateWithUnknownContent.Name, [MacDevices[4], AggregateWithUnknownContent]);
        Assert.Equal("BlackHole2ch_UID", choice.Device?.Id);
        Assert.False(choice.SavedIsNotCable);
    }

    [Fact]
    public void ChooseCable_SavedCableAbsent_StaysMissing()
    {
        // Un câble choisi et débranché n'est jamais remplacé en silence (comme les autres rôles).
        var choice = DeviceResolver.ChooseCable("old", "CABLE Input (VB-Audio Virtual Cable)", [UsbHeadset, new("c16", "CABLE In 16 Ch (VB-Audio Virtual Cable)", false)]);
        Assert.Null(choice.Device);
        Assert.False(choice.SavedIsNotCable);
    }
}
