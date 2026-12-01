using Microsoft.Extensions.Time.Testing;
using Polyglotte.Core.Metrics;

namespace Polyglotte.Core.Tests.Metrics;

public class LatencyTrackerTests
{
    private const double Loud = -20;
    private const double Quiet = -70;

    private static LatencyTracker Make(out FakeTimeProvider t)
    {
        t = new FakeTimeProvider();
        return new LatencyTracker(t);
    }

    [Fact]
    public void NoSample_AverageIsNull()
    {
        var l = Make(out _);
        Assert.Null(l.Average);
    }

    [Fact]
    public void MeasuresFromGateOpenToFirstNonSilentAudio()
    {
        var l = Make(out var t);
        l.SpeechStarted();
        t.Advance(TimeSpan.FromMilliseconds(500));
        l.AudioReceived(Quiet); // flux continu de silence : ne compte pas
        t.Advance(TimeSpan.FromMilliseconds(700));
        l.AudioReceived(Loud);
        Assert.Equal(TimeSpan.FromMilliseconds(1200), l.Average);
    }

    [Fact]
    public void AudioWithoutSpeech_IsIgnored()
    {
        var l = Make(out var t);
        l.AudioReceived(Loud);
        t.Advance(TimeSpan.FromSeconds(1));
        l.AudioReceived(Loud);
        Assert.Null(l.Average);
    }

    [Fact]
    public void ThresholdIsMinus50Dbfs()
    {
        var l = Make(out var t);
        l.SpeechStarted();
        t.Advance(TimeSpan.FromSeconds(1));
        l.AudioReceived(-50); // pas strictement au-dessus de -50 : silence
        l.AudioReceived(double.NegativeInfinity);
        Assert.Null(l.Average);
        t.Advance(TimeSpan.FromSeconds(1));
        l.AudioReceived(-49.9);
        Assert.Equal(TimeSpan.FromSeconds(2), l.Average);
    }

    [Fact]
    public void OnlyFirstAudioAfterOpening_IsMeasured()
    {
        var l = Make(out var t);
        l.SpeechStarted();
        t.Advance(TimeSpan.FromSeconds(1));
        l.AudioReceived(Loud);
        t.Advance(TimeSpan.FromSeconds(3));
        l.AudioReceived(Loud); // plus de phrase en attente
        Assert.Equal(TimeSpan.FromSeconds(1), l.Average);
    }

    [Fact]
    public void AverageOfLastTen()
    {
        var l = Make(out var t);
        // 11 phrases : 10 s de latence pour la première (sortie de la fenêtre), puis 1..10 × 100 ms.
        l.SpeechStarted();
        t.Advance(TimeSpan.FromSeconds(9));
        l.AudioReceived(Loud);
        for (var i = 1; i <= 10; i++)
        {
            t.Advance(TimeSpan.FromSeconds(2)); // la sortie précédente est finie
            l.SpeechStarted();
            t.Advance(TimeSpan.FromMilliseconds(100 * i));
            l.AudioReceived(Loud);
        }
        Assert.Equal(TimeSpan.FromMilliseconds(550), l.Average);
    }

    [Fact]
    public void TailOfPreviousTranslation_IsNotTheNextOnset()
    {
        var l = Make(out var t);
        l.SpeechStarted();
        t.Advance(TimeSpan.FromSeconds(1));
        l.AudioReceived(Loud); // phrase 1 : 1 s
        t.Advance(TimeSpan.FromMilliseconds(250));
        l.SpeechStarted(); // phrase 2 commence pendant que la traduction 1 joue encore
        l.AudioReceived(Loud); // suite de la traduction 1 (bloc de 250 ms) : pas un début
        t.Advance(TimeSpan.FromMilliseconds(250));
        l.AudioReceived(Loud);
        t.Advance(TimeSpan.FromMilliseconds(250));
        l.AudioReceived(Quiet);
        t.Advance(TimeSpan.FromMilliseconds(500));
        l.AudioReceived(Loud); // début de la traduction 2 : 1 s après l'ouverture
        Assert.Equal(TimeSpan.FromSeconds(1), l.Average);
    }

    [Fact]
    public void SecondOpeningBeforeAnyAudio_KeepsTheFirst()
    {
        var l = Make(out var t);
        l.SpeechStarted();
        t.Advance(TimeSpan.FromMilliseconds(800));
        l.SpeechStarted(); // courte pause dans la même phrase
        t.Advance(TimeSpan.FromMilliseconds(700));
        l.AudioReceived(Loud);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), l.Average);
    }

    [Fact]
    public void StaleOpening_IsDiscarded()
    {
        var l = Make(out var t);
        l.SpeechStarted(); // jamais traduite
        t.Advance(TimeSpan.FromSeconds(30));
        l.SpeechStarted();
        t.Advance(TimeSpan.FromSeconds(2));
        l.AudioReceived(Loud);
        Assert.Equal(TimeSpan.FromSeconds(2), l.Average);
    }

    [Fact]
    public void AudioLongAfterOpening_IsNotASample()
    {
        var l = Make(out var t);
        l.SpeechStarted();
        t.Advance(TimeSpan.FromSeconds(30));
        l.AudioReceived(Loud);
        Assert.Null(l.Average);
    }

    [Fact]
    public void Reset_ForgetsPendingOpening()
    {
        var l = Make(out var t);
        l.SpeechStarted();
        l.Reset();
        t.Advance(TimeSpan.FromSeconds(1));
        l.AudioReceived(Loud);
        Assert.Null(l.Average);
    }
}
