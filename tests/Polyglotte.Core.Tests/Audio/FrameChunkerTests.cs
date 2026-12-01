using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

public class FrameChunkerTests
{
    [Fact]
    public void Chunker_SplitsAndKeepsRemainder()
    {
        var ch = new FrameChunker(3200);
        Assert.Empty(ch.Push(new byte[3000]));
        var frames = ch.Push(new byte[7000]); // 10000 au total
        Assert.Equal(3, frames.Count);
        Assert.All(frames, f => Assert.Equal(3200, f.Length));
        Assert.Single(ch.Push(new byte[3000])); // reste 400 + 3000 = 3400
    }

    [Fact]
    public void Chunker_PreservesByteOrder()
    {
        var ch = new FrameChunker(4);
        Assert.Empty(ch.Push(new byte[] { 1, 2, 3 }));
        var frames = ch.Push(new byte[] { 4, 5, 6, 7, 8, 9 });
        Assert.Equal(2, frames.Count);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, frames[0]);
        Assert.Equal(new byte[] { 5, 6, 7, 8 }, frames[1]);
    }
}
