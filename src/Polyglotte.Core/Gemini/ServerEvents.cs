namespace Polyglotte.Core.Gemini;

public abstract record ServerEvent;

public sealed record SetupComplete : ServerEvent;
public sealed record AudioOut(byte[] Pcm24k) : ServerEvent;
public sealed record InputTranscript(string Text, string? Language) : ServerEvent;
public sealed record OutputTranscript(string Text) : ServerEvent;
public sealed record TurnComplete : ServerEvent;
public sealed record Usage(long InputTokens, long OutputTokens) : ServerEvent;
public sealed record GoAway(TimeSpan TimeLeft) : ServerEvent;
public sealed record ResumptionUpdate(string? Handle, bool Resumable) : ServerEvent;
public sealed record ServerError(string Message) : ServerEvent;
