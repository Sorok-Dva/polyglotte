using System.Text.Json.Nodes;
using Polyglotte.Core.Gemini;

namespace Polyglotte.Core.Tests.Gemini;

public class GeminiMessagesTests
{
    [Fact]
    public void BuildSetup_Outbound_HasTranslationConfigAndTranscriptions()
    {
        var root = JsonNode.Parse(GeminiMessages.BuildSetup(new(GeminiMessages.Model, "en", true)))!;
        var j = root["setup"]!;
        Assert.Equal("models/gemini-3.5-live-translate-preview", (string)j["model"]!);
        Assert.Equal("AUDIO", (string)j["generationConfig"]!["responseModalities"]![0]!);
        Assert.Equal("en", (string)j["generationConfig"]!["translationConfig"]!["targetLanguageCode"]!);
        Assert.True((bool)j["generationConfig"]!["translationConfig"]!["echoTargetLanguage"]!);
        Assert.NotNull(j["inputAudioTranscription"]);
        Assert.NotNull(j["outputAudioTranscription"]);
        Assert.NotNull(j["sessionResumption"]);
        Assert.Empty(j["sessionResumption"]!.AsObject());
        Assert.Null(j["systemInstruction"]);
    }

    [Fact]
    public void BuildSetup_WithGlossaryAndHandle_IncludesBoth()
    {
        var j = JsonNode.Parse(GeminiMessages.BuildSetup(
            new(GeminiMessages.Model, "fr", false, "Glossaire: Foo=Bar", "h-123")))!["setup"]!;
        Assert.Equal("Glossaire: Foo=Bar", (string)j["systemInstruction"]!["parts"]![0]!["text"]!);
        Assert.Equal("h-123", (string)j["sessionResumption"]!["handle"]!);
        Assert.False((bool)j["generationConfig"]!["translationConfig"]!["echoTargetLanguage"]!);
    }

    [Fact]
    public void BuildSetup_EmptyInstruction_OmitsSystemInstruction()
    {
        var j = JsonNode.Parse(GeminiMessages.BuildSetup(new(GeminiMessages.Model, "en", true, ""))) !["setup"]!;
        Assert.Null(j["systemInstruction"]);
    }

    [Fact]
    public void BuildAudio_RoundTripsBase64AndMime()
    {
        byte[] pcm = { 1, 2, 3, 250, 255 };
        var a = JsonNode.Parse(GeminiMessages.BuildAudio(pcm))!["realtimeInput"]!["audio"]!;
        Assert.Equal("audio/pcm;rate=16000", (string)a["mimeType"]!);
        Assert.Equal(pcm, Convert.FromBase64String((string)a["data"]!));
    }

    [Fact]
    public void BuildAudioStreamEnd_IsRealtimeInputFlag()
    {
        var j = JsonNode.Parse(GeminiMessages.BuildAudioStreamEnd())!;
        Assert.True((bool)j["realtimeInput"]!["audioStreamEnd"]!);
    }

    [Fact]
    public void Parse_SetupComplete()
    {
        Assert.IsType<SetupComplete>(Assert.Single(GeminiMessages.Parse("""{"setupComplete":{}}""")));
    }

    [Fact]
    public void Parse_ServerContent_YieldsAudioAndBothTranscripts()
    {
        var b64 = Convert.ToBase64String(new byte[] { 9, 8, 7 });
        var json = $$$"""
        {"serverContent":{
          "modelTurn":{"parts":[{"inlineData":{"mimeType":"audio/pcm;rate=24000","data":"{{{b64}}}"}}]},
          "inputTranscription":{"text":" ich ein Wohlbefinden habe","languageCode":"de"},
          "outputTranscription":{"text":" aussi que j'ai un bien-être","languageCode":"fr"} } }
        """;
        var ev = GeminiMessages.Parse(json);
        Assert.Equal(3, ev.Count);
        Assert.Equal(new byte[] { 9, 8, 7 }, Assert.IsType<AudioOut>(ev[0]).Pcm24k);
        var inT = Assert.IsType<InputTranscript>(ev[1]);
        Assert.Equal(" ich ein Wohlbefinden habe", inT.Text);
        Assert.Equal("de", inT.Language);
        Assert.Equal(" aussi que j'ai un bien-être", Assert.IsType<OutputTranscript>(ev[2]).Text);
    }

    [Fact]
    public void Parse_InputTranscriptWithoutLanguage_HasNullLanguage()
    {
        var ev = GeminiMessages.Parse("""{"serverContent":{"inputTranscription":{"text":"x"}}}""");
        Assert.Null(Assert.IsType<InputTranscript>(Assert.Single(ev)).Language);
    }

    [Fact]
    public void Parse_TurnComplete()
    {
        var ev = GeminiMessages.Parse("""{"serverContent":{"turnComplete":true}}""");
        Assert.IsType<TurnComplete>(Assert.Single(ev));
    }

    [Theory]
    [InlineData("50s", 50.0)]
    [InlineData("12s", 12.0)]
    [InlineData("1.5s", 1.5)]
    [InlineData("0s", 0.0)]
    [InlineData("n'importe quoi", 0.0)]
    public void Parse_GoAway_ParsesDuration(string timeLeft, double seconds)
    {
        var ev = GeminiMessages.Parse($$$"""{"goAway":{"timeLeft":"{{{timeLeft}}}"}}""");
        Assert.Equal(TimeSpan.FromSeconds(seconds), Assert.IsType<GoAway>(Assert.Single(ev)).TimeLeft);
    }

    [Fact]
    public void Parse_GoAway_WithoutTimeLeft_IsZero()
    {
        var ev = GeminiMessages.Parse("""{"goAway":{}}""");
        Assert.Equal(TimeSpan.Zero, Assert.IsType<GoAway>(Assert.Single(ev)).TimeLeft);
    }

    [Fact]
    public void Parse_Usage()
    {
        var json = """{"serverContent":{},"usageMetadata":{"promptTokenCount":25,"responseTokenCount":25,"totalTokenCount":50,"promptTokensDetails":[{"modality":"AUDIO","tokenCount":25}],"responseTokensDetails":[{"modality":"AUDIO","tokenCount":25}]}}""";
        var u = Assert.IsType<Usage>(Assert.Single(GeminiMessages.Parse(json)));
        Assert.Equal(25, u.InputTokens);
        Assert.Equal(25, u.OutputTokens);
    }

    [Fact]
    public void Parse_ResumptionUpdate()
    {
        var ev = GeminiMessages.Parse("""{"sessionResumptionUpdate":{"newHandle":"a9a3","resumable":true}}""");
        var r = Assert.IsType<ResumptionUpdate>(Assert.Single(ev));
        Assert.Equal("a9a3", r.Handle);
        Assert.True(r.Resumable);
    }

    [Fact]
    public void Parse_ResumptionUpdate_NotResumable_NoHandle()
    {
        var ev = GeminiMessages.Parse("""{"sessionResumptionUpdate":{"resumable":false}}""");
        var r = Assert.IsType<ResumptionUpdate>(Assert.Single(ev));
        Assert.Null(r.Handle);
        Assert.False(r.Resumable);
    }

    [Theory]
    [InlineData("""{"foo":1}""")]
    [InlineData("""{"serverContent":{"modelTurn":{"parts":[{"text":"hi"},{"inlineData":{}}]}}}""")]
    [InlineData("""{"serverContent":"oops","goAway":5,"usageMetadata":[]}""")]
    [InlineData("""{"serverContent":{"modelTurn":"x"}}""")]
    [InlineData("""{"serverContent":{"modelTurn":{"parts":[5]}}}""")]
    [InlineData("""{"serverContent":{"modelTurn":{"parts":"x"}}}""")]
    [InlineData("""{"serverContent":{"modelTurn":{"parts":[{"inlineData":"x"}]}}}""")]
    [InlineData("""{"serverContent":{"modelTurn":{"parts":[{"inlineData":{"data":5}}]}}}""")]
    [InlineData("""{"serverContent":{"inputTranscription":"x"}}""")]
    [InlineData("""{"serverContent":{"outputTranscription":[1]}}""")]
    [InlineData("""{"serverContent":{"turnComplete":"yes"}}""")]
    [InlineData("""{"usageMetadata":[1]}""")]
    [InlineData("""{"sessionResumptionUpdate":5}""")]
    [InlineData("""{"setupComplete":5}""")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    public void Parse_UnknownOrOddShapes_IgnoredWithoutThrowing(string json)
    {
        Assert.Empty(GeminiMessages.Parse(json));
    }

    [Fact]
    public void Parse_InvalidJson_ReturnsServerError()
    {
        var ev = GeminiMessages.Parse("{not json");
        var e = Assert.IsType<ServerError>(Assert.Single(ev));
        Assert.StartsWith("invalid JSON", e.Message);
    }
}
