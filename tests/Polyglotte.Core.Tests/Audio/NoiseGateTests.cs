using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

public class NoiseGateTests
{
    // Trame constante : RMS = |valeur|. Quiet ≈ -60 dBFS (valeur 30+tag), loud ≈ -20 dBFS.
    private static byte[] Frame(short value)
    {
        var buf = new byte[AudioConstants.InputFrameBytes];
        for (var i = 0; i < buf.Length; i += 2) BitConverter.TryWriteBytes(buf.AsSpan(i), value);
        return buf;
    }

    private static byte[] Quiet(int tag = 0) => Frame((short)(30 + tag));
    private static byte[] Loud() => Frame(3277);

    [Fact]
    public void Silence_SendsNothing()
    {
        var gate = new NoiseGate(new GateOptions());
        for (var i = 0; i < 20; i++)
        {
            Assert.Empty(gate.Process(new byte[AudioConstants.InputFrameBytes]));
            Assert.False(gate.IsOpen);
        }
    }

    [Fact]
    public void Opening_FlushesPreRollThenCurrent()
    {
        var gate = new NoiseGate(new GateOptions());
        var q = Enumerable.Range(1, 5).Select(i => Quiet(i)).ToArray();
        var opened = 0;
        gate.Opened += () => opened++;
        foreach (var f in q) Assert.Empty(gate.Process(f));
        var loud = Loud();

        var output = gate.Process(loud);

        Assert.Equal(new[] { q[2], q[3], q[4], loud }, output);
        Assert.True(gate.IsOpen);
        Assert.Equal(1, opened);
    }

    [Fact]
    public void Hangover_KeepsSendingThenCloses()
    {
        var gate = new NoiseGate(new GateOptions());
        var closed = 0;
        gate.Closed += () => closed++;
        gate.Process(Loud());

        for (var i = 0; i < 6; i++)
        {
            var q = Quiet(i);
            Assert.Equal(new[] { q }, gate.Process(q));
            Assert.True(gate.IsOpen);
        }
        Assert.Equal(0, closed);

        Assert.Empty(gate.Process(Quiet(7)));
        Assert.False(gate.IsOpen);
        Assert.Equal(1, closed);

        Assert.Empty(gate.Process(Quiet(8)));
        Assert.Equal(1, closed);
    }

    [Fact]
    public void LoudDuringHangover_ResetsHangover()
    {
        var gate = new NoiseGate(new GateOptions());
        gate.Process(Loud());
        for (var i = 0; i < 5; i++) gate.Process(Quiet(i));
        Assert.Single(gate.Process(Loud()));

        for (var i = 0; i < 6; i++)
        {
            Assert.Single(gate.Process(Quiet(i)));
            Assert.True(gate.IsOpen);
        }
        Assert.Empty(gate.Process(Quiet(9)));
        Assert.False(gate.IsOpen);
    }

    [Fact]
    public void PreRoll_AfterClose_ContainsOnlyFramesNotYetSent()
    {
        var gate = new NoiseGate(new GateOptions());
        gate.Process(Loud());
        for (var i = 0; i < 7; i++) gate.Process(Quiet(i)); // 6 envoyées + 1 qui ferme
        var q = Enumerable.Range(20, 2).Select(i => Quiet(i)).ToArray();
        foreach (var f in q) Assert.Empty(gate.Process(f));
        var loud = Loud();

        var output = gate.Process(loud);

        // Pré-roll : la trame de fermeture (non envoyée) + les 2 calmes suivantes ; aucune trame déjà envoyée.
        Assert.Equal(4, output.Count);
        Assert.Equal(Quiet(6), output[0]);
        Assert.Equal(q[0], output[1]);
        Assert.Equal(q[1], output[2]);
        Assert.Equal(loud, output[3]);
    }
}
