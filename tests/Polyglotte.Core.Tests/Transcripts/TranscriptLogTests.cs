using Polyglotte.Core.Lanes;
using Polyglotte.Core.Transcripts;

namespace Polyglotte.Core.Tests.Transcripts;

public class TranscriptLogTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 20, 0, 0, TimeSpan.Zero);

    private static TranscriptLine Line(Guid id, string translated, LaneId lane = LaneId.Inbound) =>
        new(id, T0, lane, translated, "orig", "de");

    [Fact]
    public void Update_AddsThenReplacesSameLine()
    {
        var log = new TranscriptLog(10);
        var id = Guid.NewGuid();

        var c1 = log.Update(Line(id, "Bon"));
        Assert.Equal(TranscriptChangeKind.Added, c1.Kind);
        Assert.Equal(0, c1.Index);

        var c2 = log.Update(Line(id, "Bonjour"));
        Assert.Equal(TranscriptChangeKind.Updated, c2.Kind);
        Assert.Equal(0, c2.Index);
        Assert.Equal("Bonjour", Assert.Single(log.Lines).Translated);
    }

    [Fact]
    public void LateUpdateOfClosedLine_IsIgnored()
    {
        var log = new TranscriptLog(10);
        var id = Guid.NewGuid();
        log.Update(Line(id, "Bon"));
        log.Close(Line(id, "Bonjour à tous"));

        var late = log.Update(Line(id, "Bonjour")); // levé hors du verrou, arrivé après la fermeture
        Assert.Equal(TranscriptChangeKind.Ignored, late.Kind);
        Assert.Equal("Bonjour à tous", Assert.Single(log.Lines).Translated);
        Assert.True(log.IsClosed(id));
    }

    [Fact]
    public void CloseBeforeAnyUpdate_AddsTheLine_AndLaterUpdatesAreIgnored()
    {
        var log = new TranscriptLog(10);
        var id = Guid.NewGuid();
        var c = log.Close(Line(id, "Salut"));
        Assert.Equal(TranscriptChangeKind.Added, c.Kind);
        Assert.Equal(TranscriptChangeKind.Ignored, log.Update(Line(id, "Sal")).Kind);
        Assert.Equal("Salut", Assert.Single(log.Lines).Translated);
    }

    [Fact]
    public void SecondClose_IsIgnored()
    {
        var log = new TranscriptLog(10);
        var id = Guid.NewGuid();
        log.Close(Line(id, "Salut"));
        Assert.Equal(TranscriptChangeKind.Ignored, log.Close(Line(id, "Autre")).Kind);
        Assert.Equal("Salut", Assert.Single(log.Lines).Translated);
    }

    [Fact]
    public void UpdatesTargetTheirOwnLine()
    {
        var log = new TranscriptLog(10);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        log.Update(Line(a, "A1"));
        log.Update(Line(b, "B1", LaneId.Outbound));
        var c = log.Update(Line(a, "A2"));
        Assert.Equal(TranscriptChangeKind.Updated, c.Kind);
        Assert.Equal(0, c.Index);
        Assert.Equal(["A2", "B1"], log.Lines.Select(l => l.Translated));
    }

    [Fact]
    public void Capacity_DropsOldestLines()
    {
        var log = new TranscriptLog(3);
        TranscriptChange last = default;
        for (var i = 0; i < 4; i++) last = log.Close(Line(Guid.NewGuid(), $"L{i}"));
        Assert.Equal(TranscriptChangeKind.Added, last.Kind);
        Assert.Equal(1, last.RemovedFromStart);
        Assert.Equal(2, last.Index);
        Assert.Equal(["L1", "L2", "L3"], log.Lines.Select(l => l.Translated));
    }

    [Fact]
    public void Clear_EmptiesButStillIgnoresClosedLines()
    {
        var log = new TranscriptLog(10);
        var closed = Guid.NewGuid();
        var open = Guid.NewGuid();
        log.Close(Line(closed, "Fini"));
        log.Update(Line(open, "En cours"));
        log.Clear();
        Assert.Empty(log.Lines);

        Assert.Equal(TranscriptChangeKind.Ignored, log.Update(Line(closed, "Fin")).Kind);
        Assert.Equal(TranscriptChangeKind.Added, log.Update(Line(open, "En cours…")).Kind);
    }

    [Fact]
    public void LastLine_ReturnsNewestOfLane()
    {
        var log = new TranscriptLog(10);
        Assert.Null(log.LastLine(LaneId.Outbound));
        log.Update(Line(Guid.NewGuid(), "out1", LaneId.Outbound));
        log.Update(Line(Guid.NewGuid(), "in1", LaneId.Inbound));
        Assert.Equal("out1", log.LastLine(LaneId.Outbound)!.Translated);
        Assert.Equal("in1", log.LastLine(LaneId.Inbound)!.Translated);
    }

    [Fact]
    public void ClosedIdMemory_IsBounded()
    {
        var log = new TranscriptLog(2);
        var first = Guid.NewGuid();
        log.Close(Line(first, "x"));
        for (var i = 0; i < 100; i++) log.Close(Line(Guid.NewGuid(), "y"));
        Assert.False(log.IsClosed(first)); // oublié : la mémoire ne croît pas indéfiniment
        Assert.Equal(2, log.Lines.Count);
    }
}
