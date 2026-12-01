using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Polyglotte.Core.Gemini;

public static class GeminiMessages
{
    public const string Model = "gemini-3.5-live-translate-preview";

    public static string BuildSetup(GeminiSetup s)
    {
        var setup = new JsonObject
        {
            ["model"] = $"models/{s.Model}",
            ["generationConfig"] = new JsonObject
            {
                ["responseModalities"] = new JsonArray("AUDIO"),
                ["translationConfig"] = new JsonObject
                {
                    ["targetLanguageCode"] = s.TargetLanguageCode,
                    ["echoTargetLanguage"] = s.EchoTargetLanguage,
                },
            },
            ["inputAudioTranscription"] = new JsonObject(),
            ["outputAudioTranscription"] = new JsonObject(),
            ["sessionResumption"] = s.ResumptionHandle is null
                ? new JsonObject()
                : new JsonObject { ["handle"] = s.ResumptionHandle },
        };
        if (!string.IsNullOrEmpty(s.SystemInstruction))
            setup["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray(new JsonObject { ["text"] = s.SystemInstruction }),
            };
        return new JsonObject { ["setup"] = setup }.ToJsonString();
    }

    public static string BuildAudio(ReadOnlySpan<byte> pcm16k) =>
        new JsonObject
        {
            ["realtimeInput"] = new JsonObject
            {
                ["audio"] = new JsonObject
                {
                    ["data"] = Convert.ToBase64String(pcm16k),
                    ["mimeType"] = "audio/pcm;rate=16000",
                },
            },
        }.ToJsonString();

    public static string BuildAudioStreamEnd() =>
        new JsonObject { ["realtimeInput"] = new JsonObject { ["audioStreamEnd"] = true } }.ToJsonString();

    public static IReadOnlyList<ServerEvent> Parse(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException ex) { return new ServerEvent[] { new ServerError($"invalid JSON: {ex.Message}") }; }

        var events = new List<ServerEvent>();
        if (root is not JsonObject msg) return events;

        if (msg["setupComplete"] is JsonObject) events.Add(new SetupComplete());

        if (msg["serverContent"] is JsonObject sc)
        {
            if (sc["modelTurn"] is JsonObject mt && mt["parts"] is JsonArray parts)
                foreach (var part in parts)
                    if (part is JsonObject p && p["inlineData"] is JsonObject inline
                        && Str(inline["data"]) is { } data && TryDecode(data) is { } pcm)
                        events.Add(new AudioOut(pcm));
            if (sc["inputTranscription"] is JsonObject it && Str(it["text"]) is { } itText)
                events.Add(new InputTranscript(itText, Str(it["languageCode"])));
            if (sc["outputTranscription"] is JsonObject ot && Str(ot["text"]) is { } otText)
                events.Add(new OutputTranscript(otText));
            if (Bool(sc["turnComplete"])) events.Add(new TurnComplete());
        }

        if (msg["usageMetadata"] is JsonObject um)
            events.Add(new Usage(Long(um["promptTokenCount"]), Long(um["responseTokenCount"])));

        if (msg["goAway"] is JsonObject ga)
            events.Add(new GoAway(ParseDuration(Str(ga["timeLeft"]))));

        if (msg["sessionResumptionUpdate"] is JsonObject ru)
            events.Add(new ResumptionUpdate(Str(ru["newHandle"]), Bool(ru["resumable"])));

        return events;
    }

    private static string? Str(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool Bool(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static long Long(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<long>(out var l) ? l : 0;

    private static byte[]? TryDecode(string b64)
    {
        try { return Convert.FromBase64String(b64); }
        catch (FormatException) { return null; }
    }

    private static TimeSpan ParseDuration(string? s)
    {
        if (s is { Length: > 1 } && s[^1] == 's'
            && double.TryParse(s.AsSpan(0, s.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var sec)
            && double.IsFinite(sec) && sec >= 0 && sec < TimeSpan.MaxValue.TotalSeconds)
            return TimeSpan.FromSeconds(sec);
        return TimeSpan.Zero;
    }
}
