using Microsoft.Extensions.Time.Testing;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Transcripts;

namespace Polyglotte.Core.Tests.Transcripts;

public class TranscriptAssemblerTests
{
    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(1.2);

    private static (TranscriptAssembler a, FakeTimeProvider t, List<TranscriptLine> updated, List<TranscriptLine> closed) Make()
    {
        var t = new FakeTimeProvider();
        var a = new TranscriptAssembler(LaneId.Inbound, t, Gap);
        var updated = new List<TranscriptLine>();
        var closed = new List<TranscriptLine>();
        a.LineUpdated += updated.Add;
        a.LineClosed += closed.Add;
        return (a, t, updated, closed);
    }

    [Fact]
    public void Transcript_PauseClosesLine()
    {
        var (a, t, updated, closed) = Make();
        a.AddInput("Hallo", "de");
        a.AddOutput("Bonjour");
        t.Advance(TimeSpan.FromSeconds(1));
        a.Tick();
        Assert.Empty(closed);
        t.Advance(TimeSpan.FromSeconds(0.3));
        a.Tick();
        var line = Assert.Single(closed);
        Assert.Equal("Bonjour", line.Translated);
        Assert.Equal("Hallo", line.Original);
        Assert.Equal("de", line.Language);
        Assert.Equal(LaneId.Inbound, line.Lane);
        Assert.Equal(updated[0].Id, line.Id);
        a.Tick();
        Assert.Single(closed);
    }

    [Fact]
    public void Transcript_TurnCompleteClosesLine_FragmentsConcatenated()
    {
        var (a, _, updated, closed) = Make();
        a.AddInput("Wie ", "de");
        a.AddInput("geht's", null);
        a.AddOutput("Comment");
        a.AddOutput(" ça va");
        a.TurnComplete();
        var line = Assert.Single(closed);
        Assert.Equal("Comment ça va", line.Translated);
        Assert.Equal("Wie geht's", line.Original);
        Assert.Equal("de", line.Language);
        Assert.All(updated, u => Assert.Equal(line.Id, u.Id));
        Assert.Equal(4, updated.Count);

        a.AddOutput("Suite");
        a.TurnComplete();
        Assert.NotEqual(line.Id, closed[1].Id);
    }

    [Fact]
    public void Transcript_InputOnlyLine_IsUpdated_EmptyLineNotClosed()
    {
        var (a, _, updated, closed) = Make();
        a.TurnComplete();
        Assert.Empty(closed);
        a.AddInput("Hallo", "de");
        Assert.Equal("", Assert.Single(updated).Translated);
        a.TurnComplete();
        Assert.Single(closed);
    }

    [Fact]
    public void Transcript_PauseSinceLastFragment_NotFirst()
    {
        var (a, t, _, closed) = Make();
        a.AddOutput("a");
        t.Advance(TimeSpan.FromSeconds(1));
        a.AddOutput("b");
        t.Advance(TimeSpan.FromSeconds(1));
        a.Tick();
        Assert.Empty(closed);
    }
}
