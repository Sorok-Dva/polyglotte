#pragma warning disable xUnit1031 // attente bloquante voulue dans des tests de concurrence
using Microsoft.Extensions.Time.Testing;
using Polyglotte.Core.Modes;

namespace Polyglotte.Core.Tests.Modes;

public class VoiceModeControllerTests
{
    private static readonly TimeSpan Fb = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan Rec = TimeSpan.FromSeconds(3);

    private readonly FakeTimeProvider _time = new();
    private readonly VoiceModeController _c;
    private readonly List<Cue> _cues = new();
    private readonly List<VoiceMode> _changes = new();

    public VoiceModeControllerTests()
    {
        _c = new VoiceModeController(_time, Fb, Rec);
        _c.CueRequested += _cues.Add;
        _c.EffectiveChanged += _changes.Add;
    }

    private void Wait(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

    [Fact]
    public void InitialState_IsTranslate()
    {
        Assert.Equal(VoiceMode.Translate, _c.Requested);
        Assert.Equal(VoiceMode.Translate, _c.Effective);
        Assert.Null(_c.FallbackReason);
    }

    [Fact]
    public void UnhealthyShorterThanDelay_NoFallback()
    {
        _c.ReportLaneHealth(false, "x");
        Wait(1.4);
        _c.ReportLaneHealth(true, null);
        Wait(5);
        Assert.Equal(VoiceMode.Translate, _c.Effective);
        Assert.Empty(_cues);
    }

    [Fact]
    public void UnhealthyPastDelay_FallsBackToDirect_WithCueAndReason()
    {
        _c.ReportLaneHealth(false, "Connexion perdue");
        Wait(1.5);
        Assert.Equal(VoiceMode.Direct, _c.Effective);
        Assert.Equal(VoiceMode.Translate, _c.Requested);
        Assert.Equal("Connexion perdue", _c.FallbackReason);
        Assert.Equal(new[] { Cue.FallbackToDirect }, _cues);
        Assert.Equal(new[] { VoiceMode.Direct }, _changes);
    }

    [Fact]
    public void RepeatedUnhealthyReports_KeepOriginalStart_AndUpdateReason()
    {
        _c.ReportLaneHealth(false, "a");
        Wait(1.0);
        _c.ReportLaneHealth(false, "b");
        Wait(0.5);
        Assert.Equal(VoiceMode.Direct, _c.Effective);
        Assert.Equal("b", _c.FallbackReason);
        _c.ReportLaneHealth(false, "c");
        Assert.Equal("c", _c.FallbackReason);
    }

    [Fact]
    public void IdleLane_DoesNotFallBack()
    {
        for (var i = 0; i < 20; i++)
        {
            _c.ReportLaneHealth(true, null);
            Wait(1);
        }
        Assert.Equal(VoiceMode.Translate, _c.Effective);
        Assert.Empty(_cues);
    }

    [Fact]
    public void Recovery_AfterStableHealth_BackToTranslate()
    {
        _c.ReportLaneHealth(false, "x");
        Wait(1.5);
        _c.ReportLaneHealth(true, null);
        Wait(2.9);
        Assert.Equal(VoiceMode.Direct, _c.Effective);
        Wait(0.1);
        Assert.Equal(VoiceMode.Translate, _c.Effective);
        Assert.Null(_c.FallbackReason);
        Assert.Equal(new[] { Cue.FallbackToDirect, Cue.BackToTranslate }, _cues);
        Assert.Equal(new[] { VoiceMode.Direct, VoiceMode.Translate }, _changes);
    }

    [Fact]
    public void FlappingHealth_SingleFallbackAndSingleRecovery()
    {
        _c.ReportLaneHealth(false, "x");
        Wait(2); // un seul repli
        for (var i = 0; i < 10; i++) // instable toutes les 0,5 s pendant 10 s
        {
            _c.ReportLaneHealth(true, null);
            Wait(0.5);
            _c.ReportLaneHealth(false, "x");
            Wait(0.5);
        }
        _c.ReportLaneHealth(true, null);
        Wait(3); // puis stable
        Assert.Equal(new[] { Cue.FallbackToDirect, Cue.BackToTranslate }, _cues);
        Assert.Equal(VoiceMode.Translate, _c.Effective);
    }

    [Fact]
    public void ManualDirect_NeverAutoReturnsToTranslate()
    {
        _c.ToggleDirect();
        _c.ReportLaneHealth(false, "x");
        Wait(10);
        _c.ReportLaneHealth(true, null);
        Wait(10);
        Assert.Equal(VoiceMode.Direct, _c.Effective);
        Assert.Equal(VoiceMode.Direct, _c.Requested);
        Assert.Equal(new[] { Cue.ManualDirect }, _cues);
    }

    [Fact]
    public void HealthChangesWhileManualDirect_NoCues()
    {
        _c.ToggleDirect();
        _cues.Clear();
        _changes.Clear();
        _c.ReportLaneHealth(false, "x");
        Wait(5);
        _c.ReportLaneHealth(true, null);
        Wait(5);
        Assert.Empty(_cues);
        Assert.Empty(_changes);
        Assert.Null(_c.FallbackReason);
    }

    [Fact]
    public void ManualDirect_CancelsPendingFallbackTimer()
    {
        _c.ReportLaneHealth(false, "x");
        Wait(1);
        _c.ToggleDirect();
        Wait(5);
        Assert.Equal(new[] { Cue.ManualDirect }, _cues);
    }

    [Fact]
    public void ManualDirect_ClearsFallbackReason_AndPlaysManualCue()
    {
        _c.ReportLaneHealth(false, "x");
        Wait(2);
        _cues.Clear();
        _c.ToggleDirect();
        Assert.Null(_c.FallbackReason);
        Assert.Equal(new[] { Cue.ManualDirect }, _cues);
        Assert.Equal(VoiceMode.Direct, _c.Requested);
    }

    [Fact]
    public void ToggleDirectToTranslate_Healthy_ManualTranslate()
    {
        _c.ToggleDirect();
        _cues.Clear();
        _c.ToggleDirect();
        Assert.Equal(VoiceMode.Translate, _c.Effective);
        Assert.Equal(new[] { Cue.ManualTranslate }, _cues);
    }

    [Fact]
    public void ToggleDirectToTranslate_WhileLongUnhealthy_ImmediateFallbackSingleCue()
    {
        _c.ToggleDirect();
        _c.ReportLaneHealth(false, "Panne");
        Wait(2);
        _cues.Clear();
        _c.ToggleDirect();
        Assert.Equal(VoiceMode.Translate, _c.Requested);
        Assert.Equal(VoiceMode.Direct, _c.Effective);
        Assert.Equal("Panne", _c.FallbackReason);
        Assert.Equal(new[] { Cue.FallbackToDirect }, _cues);
    }

    [Fact]
    public void ToggleDirectToTranslate_WhileBrieflyUnhealthy_TimerContinuesFromOriginalStart()
    {
        _c.ToggleDirect();
        _c.ReportLaneHealth(false, "x");
        Wait(1);
        _cues.Clear();
        _c.ToggleDirect();
        Assert.Equal(VoiceMode.Translate, _c.Effective);
        Assert.Equal(new[] { Cue.ManualTranslate }, _cues);
        Wait(0.5);
        Assert.Equal(VoiceMode.Direct, _c.Effective);
        Assert.Equal(new[] { Cue.ManualTranslate, Cue.FallbackToDirect }, _cues);
    }

    [Fact]
    public void ToggleMute_RestoresPreviousMode()
    {
        _c.ToggleMute();
        Assert.Equal(VoiceMode.Mute, _c.Effective);
        _c.ToggleMute();
        Assert.Equal(VoiceMode.Translate, _c.Effective);

        _c.ToggleDirect();
        _c.ToggleMute();
        _c.ToggleMute();
        Assert.Equal(VoiceMode.Direct, _c.Requested);
        Assert.Equal(
            new[] { Cue.Muted, Cue.Unmuted, Cue.ManualDirect, Cue.Muted, Cue.Unmuted }, _cues);
    }

    [Fact]
    public void ToggleMute_BackToTranslateInFallback_UnmutedThenFallback()
    {
        _c.ToggleMute();
        _c.ReportLaneHealth(false, "x");
        Wait(5);
        _cues.Clear();
        _c.ToggleMute();
        Assert.Equal(VoiceMode.Direct, _c.Effective);
        Assert.Equal("x", _c.FallbackReason);
        Assert.Equal(new[] { Cue.Unmuted, Cue.FallbackToDirect }, _cues);
    }

    [Fact]
    public void ToggleDirect_FromMute_GoesToDirect()
    {
        _c.ToggleMute();
        _cues.Clear();
        _c.ToggleDirect();
        Assert.Equal(VoiceMode.Direct, _c.Requested);
        Assert.Equal(new[] { Cue.ManualDirect }, _cues);
    }

    [Fact]
    public void SetRequested_SameMode_NoOp_AndOthersMatchToggles()
    {
        _c.SetRequested(VoiceMode.Translate);
        Assert.Empty(_cues);
        _c.SetRequested(VoiceMode.Direct);
        _c.SetRequested(VoiceMode.Mute);
        _c.SetRequested(VoiceMode.Translate);
        Assert.Equal(new[] { Cue.ManualDirect, Cue.Muted, Cue.Unmuted }, _cues);
    }

    [Fact]
    public void EffectiveChanged_OnlyWhenEffectiveChanges()
    {
        _c.ToggleDirect();
        _c.ToggleDirect();
        Assert.Equal(new[] { VoiceMode.Direct, VoiceMode.Translate }, _changes);
        _c.ReportLaneHealth(true, null);
        Assert.Equal(2, _changes.Count);
    }

    [Fact]
    public void ThrowingSubscriber_DoesNotBreakController()
    {
        var c = new VoiceModeController(_time, Fb, Rec);
        var got = new List<Cue>();
        c.CueRequested += _ => throw new InvalidOperationException("boum");
        c.CueRequested += got.Add;
        c.EffectiveChanged += _ => throw new InvalidOperationException("boum");

        c.ToggleDirect();
        Assert.Equal(VoiceMode.Direct, c.Effective);
        c.ToggleDirect();
        Assert.Equal(VoiceMode.Translate, c.Effective);
        Assert.Equal(new[] { Cue.ManualDirect, Cue.ManualTranslate }, got);
    }

    [Fact]
    public void Events_AreRaisedOutsideTheLock()
    {
        var done = false;
        _c.CueRequested += _ =>
        {
            // Un autre thread doit pouvoir lire l'état pendant le callback (verrou libéré).
            var t = Task.Run(() => _c.Effective);
            done = t.Wait(TimeSpan.FromSeconds(5));
        };
        _c.ToggleDirect();
        Assert.True(done);
    }

    [Fact]
    public void SetRequestedTranslateFromMute_InFallback_UnmutedThenFallback()
    {
        _c.SetRequested(VoiceMode.Mute);
        _c.ReportLaneHealth(false, "x");
        Wait(5);
        _cues.Clear();
        _c.SetRequested(VoiceMode.Translate);
        Assert.Equal(VoiceMode.Direct, _c.Effective);
        Assert.Equal(new[] { Cue.Unmuted, Cue.FallbackToDirect }, _cues);
    }

    [Fact]
    public void ReentrantSubscriber_EventsObservedInDecisionOrder()
    {
        var c = new VoiceModeController(_time, Fb, Rec);
        var seen = new List<string>();
        var first = true;
        c.CueRequested += cue =>
        {
            seen.Add("cue:" + cue);
            if (first) { first = false; c.ToggleMute(); } // rappel réentrant, ne doit pas bloquer
        };
        c.EffectiveChanged += m => seen.Add("eff:" + m);

        c.ToggleDirect();
        // Décision 1 : Direct (eff, cue ManualDirect) ; décision 2 (réentrante) : Mute (eff, cue Muted).
        Assert.Equal(new[] { "eff:Direct", "cue:ManualDirect", "eff:Mute", "cue:Muted" }, seen);
        Assert.Equal(VoiceMode.Mute, c.Effective);
    }

    [Fact]
    public void ConcurrentCallers_LastObservedEffectiveEqualsFinalState()
    {
        var c = new VoiceModeController(TimeProvider.System, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));
        var last = VoiceMode.Translate;
        var lockObj = new object();
        c.EffectiveChanged += m => { lock (lockObj) last = m; };
        var tasks = Enumerable.Range(0, 4).Select(n => Task.Run(() =>
        {
            var rnd = new Random(n);
            for (var i = 0; i < 2000; i++)
            {
                switch (rnd.Next(4))
                {
                    case 0: c.ToggleMute(); break;
                    case 1: c.ToggleDirect(); break;
                    case 2: c.ReportLaneHealth(rnd.Next(2) == 0, "x"); break;
                    default: c.SetRequested((VoiceMode)rnd.Next(3)); break;
                }
            }
        })).ToArray();
        Task.WaitAll(tasks);
        c.ReportLaneHealth(true, null);
        // laisse le temps aux minuteries éventuelles puis vérifie la cohérence
        Thread.Sleep(100);
        lock (lockObj) Assert.Equal(c.Effective, last);
    }
}
