using Polyglotte.Core.Platform;

namespace Polyglotte.Core.Tests.Platform;

public class CoreAudioDevicesTests
{
    // Sortie réelle de pa_devices_json sur un MacBook, plus BlackHole 2ch (entrée et sortie).
    private const string Json = """
        [
          { "channels" : 1, "inputChannels" : 1, "isDefaultInput" : false, "isDefaultOutput" : false,
            "isInput" : true, "isOutput" : false, "name" : "Micro de « iPhone »",
            "outputChannels" : 0, "sampleRate" : 48000, "uid" : "6B7EDB82-99A9-4D60-913B-57FC00000003" },
          { "channels" : 1, "inputChannels" : 1, "isDefaultInput" : true, "isDefaultOutput" : false,
            "isInput" : true, "isOutput" : false, "name" : "Micro MacBook Pro",
            "outputChannels" : 0, "sampleRate" : 96000, "uid" : "BuiltInMicrophoneDevice" },
          { "channels" : 2, "inputChannels" : 0, "isDefaultInput" : false, "isDefaultOutput" : true,
            "isInput" : false, "isOutput" : true, "name" : "Haut-parleurs MacBook Pro",
            "outputChannels" : 2, "sampleRate" : 48000, "uid" : "BuiltInSpeakerDevice" },
          { "channels" : 2, "inputChannels" : 2, "isDefaultInput" : false, "isDefaultOutput" : false,
            "isInput" : true, "isOutput" : true, "name" : "BlackHole 2ch",
            "outputChannels" : 2, "sampleRate" : 48000, "uid" : "BlackHole2ch_UID" }
        ]
        """;

    [Fact]
    public void Parse_SplitsDevicesByDirection_CaptureFirst()
    {
        var list = CoreAudioDevices.Parse(Json);
        Assert.Equal(
            [
                new AudioDeviceInfo("6B7EDB82-99A9-4D60-913B-57FC00000003", "Micro de « iPhone »", true),
                new AudioDeviceInfo("BuiltInMicrophoneDevice", "Micro MacBook Pro", true),
                new AudioDeviceInfo("BlackHole2ch_UID", "BlackHole 2ch", true),
                new AudioDeviceInfo("BuiltInSpeakerDevice", "Haut-parleurs MacBook Pro", false),
                new AudioDeviceInfo("BlackHole2ch_UID", "BlackHole 2ch", false),
            ],
            list.Devices);
    }

    [Fact]
    public void Parse_ReadsDefaults()
    {
        var list = CoreAudioDevices.Parse(Json);
        Assert.Equal(new AudioDeviceInfo("BuiltInMicrophoneDevice", "Micro MacBook Pro", true), list.DefaultInput);
        Assert.Equal(new AudioDeviceInfo("BuiltInSpeakerDevice", "Haut-parleurs MacBook Pro", false), list.DefaultOutput);
    }

    [Fact]
    public void Parse_UsesChannelCounts_WhenFlagsDisagree()
    {
        // Un périphérique marqué isInput sans canal d'entrée n'est pas proposé comme micro.
        var list = CoreAudioDevices.Parse("""
            [{"uid":"x","name":"X","isInput":true,"isOutput":true,"inputChannels":0,"outputChannels":2,
              "isDefaultInput":false,"isDefaultOutput":false}]
            """);
        Assert.Equal([new AudioDeviceInfo("x", "X", false)], list.Devices);
    }

    [Fact]
    public void Parse_ToleratesMissingChannelCounts()
    {
        var list = CoreAudioDevices.Parse("""[{"uid":"x","name":"X","isInput":true,"isOutput":false}]""");
        Assert.Equal([new AudioDeviceInfo("x", "X", true)], list.Devices);
        Assert.Null(list.DefaultInput);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("{\"uid\":\"x\"}")]
    [InlineData("[{\"name\":\"sans uid\",\"isInput\":true}]")]
    [InlineData("[{\"uid\":\"\",\"name\":\"uid vide\",\"isInput\":true}]")]
    [InlineData("[42, null, \"x\"]")]
    public void Parse_InvalidOrEmpty_GivesNoDevice(string json)
    {
        var list = CoreAudioDevices.Parse(json);
        Assert.Empty(list.Devices);
        Assert.Null(list.DefaultInput);
        Assert.Null(list.DefaultOutput);
    }

    [Fact]
    public void Parse_NamelessDevice_UsesUid()
    {
        var list = CoreAudioDevices.Parse("""[{"uid":"u1","isOutput":true,"outputChannels":2}]""");
        Assert.Equal([new AudioDeviceInfo("u1", "u1", false)], list.Devices);
    }

    // ---- Périphériques agrégés / multi-sortie (ABI 3 : transportType, subDeviceUids) ------------

    private const string WithMultiOutput = """
        [
          {"uid":"BuiltInSpeakerDevice","name":"Haut-parleurs MacBook Pro","isInput":false,"isOutput":true,
           "inputChannels":0,"outputChannels":2,"isDefaultInput":false,"isDefaultOutput":false,
           "transportType":"builtin","subDeviceUids":[]},
          {"uid":"BlackHole2ch_UID","name":"BlackHole 2ch","isInput":true,"isOutput":true,
           "inputChannels":2,"outputChannels":2,"isDefaultInput":false,"isDefaultOutput":false,
           "transportType":"virtual","subDeviceUids":[]},
          {"uid":"~:AMS2_StackedOutput:0","name":"Périphérique à sortie multiple","isInput":false,"isOutput":true,
           "inputChannels":0,"outputChannels":2,"isDefaultInput":false,"isDefaultOutput":true,
           "transportType":"aggregate","subDeviceUids":["BuiltInSpeakerDevice","BlackHole2ch_UID"]},
          {"uid":"agg-nested","name":"Agrégat imbriqué","isInput":false,"isOutput":true,
           "inputChannels":0,"outputChannels":2,"isDefaultInput":false,"isDefaultOutput":false,
           "transportType":"aggregate","subDeviceUids":["~:AMS2_StackedOutput:0"]},
          {"uid":"agg-hidden","name":"Agrégat","isInput":false,"isOutput":true,
           "inputChannels":0,"outputChannels":2,"isDefaultInput":false,"isDefaultOutput":false,
           "transportType":"aggregate","subDeviceUids":["BlackHole16ch_UID"]}
        ]
        """;

    [Fact]
    public void Parse_Aggregate_ResolvesSubDeviceNames()
    {
        var list = CoreAudioDevices.Parse(WithMultiOutput);
        var multi = list.Devices.Single(d => d.Id == "~:AMS2_StackedOutput:0");
        Assert.True(multi.IsAggregate);
        Assert.Equal(["Haut-parleurs MacBook Pro", "BlackHole 2ch"], multi.SubDeviceNames);
        Assert.Equal(multi, list.DefaultOutput);
        var speakers = list.Devices.Single(d => d.Id == "BuiltInSpeakerDevice");
        Assert.False(speakers.IsAggregate);
        Assert.Empty(speakers.SubDeviceNames);
    }

    [Fact]
    public void Parse_NestedAggregate_FlattensSubDevices()
    {
        var nested = CoreAudioDevices.Parse(WithMultiOutput).Devices.Single(d => d.Id == "agg-nested");
        Assert.Equal(["Périphérique à sortie multiple", "Haut-parleurs MacBook Pro", "BlackHole 2ch"], nested.SubDeviceNames);
    }

    [Fact]
    public void Parse_UnknownSubDevice_KeepsItsUid()
    {
        var hidden = CoreAudioDevices.Parse(WithMultiOutput).Devices.Single(d => d.Id == "agg-hidden");
        Assert.Equal(["BlackHole16ch_UID"], hidden.SubDeviceNames);
    }

    [Fact]
    public void Parse_SelfReferencingAggregate_DoesNotLoop()
    {
        var list = CoreAudioDevices.Parse("""
            [{"uid":"a","name":"A","isOutput":true,"outputChannels":2,"transportType":"aggregate","subDeviceUids":["b"]},
             {"uid":"b","name":"B","isOutput":true,"outputChannels":2,"transportType":"aggregate","subDeviceUids":["a"]}]
            """);
        Assert.Equal(["B"], list.Devices.Single(d => d.Id == "a").SubDeviceNames); // jamais lui-même
    }

    [Fact]
    public void Parse_AggregateWithoutSubDevices_IsMarkedUnknown()
    {
        var list = CoreAudioDevices.Parse("""
            [{"uid":"agg","name":"Agrégat","isOutput":true,"outputChannels":2,"transportType":"aggregate","subDeviceUids":[]},
             {"uid":"spk","name":"Haut-parleurs","isOutput":true,"outputChannels":2,"transportType":"builtin"}]
            """);
        var agg = list.Devices.Single(d => d.Id == "agg");
        Assert.True(agg.IsAggregate);
        Assert.Empty(agg.SubDeviceNames);
        Assert.True(agg.SubDevicesUnknown);
        Assert.False(list.Devices.Single(d => d.Id == "spk").SubDevicesUnknown);
    }

    [Fact]
    public void Parse_AggregateContainingAnAggregateOfUnknownContent_IsMarkedUnknown()
    {
        var list = CoreAudioDevices.Parse("""
            [{"uid":"outer","name":"Externe","isOutput":true,"outputChannels":2,"transportType":"aggregate","subDeviceUids":["inner","spk"]},
             {"uid":"inner","name":"Interne","isOutput":true,"outputChannels":2,"transportType":"aggregate"},
             {"uid":"spk","name":"Haut-parleurs","isOutput":true,"outputChannels":2,"transportType":"builtin"}]
            """);
        var outer = list.Devices.Single(d => d.Id == "outer");
        Assert.Equal(["Interne", "Haut-parleurs"], outer.SubDeviceNames);
        Assert.True(outer.SubDevicesUnknown);
    }

    [Fact]
    public void Parse_AggregateWithKnownSubDevices_IsNotMarkedUnknown()
    {
        var devices = CoreAudioDevices.Parse(WithMultiOutput).Devices;
        Assert.False(devices.Single(d => d.Id == "~:AMS2_StackedOutput:0").SubDevicesUnknown);
        Assert.False(devices.Single(d => d.Id == "agg-nested").SubDevicesUnknown);
    }
}
