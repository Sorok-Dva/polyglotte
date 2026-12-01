namespace Polyglotte.Core.Gemini;

public record GeminiSetup(
    string Model,
    string TargetLanguageCode,
    bool EchoTargetLanguage,
    string? SystemInstruction = null,
    string? ResumptionHandle = null);
