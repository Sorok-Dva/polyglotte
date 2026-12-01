using Polyglotte.Core.Lanes;

namespace Polyglotte.Core.Transcripts;

public record TranscriptLine(Guid Id, DateTimeOffset Time, LaneId Lane, string Translated, string Original, string? Language);
