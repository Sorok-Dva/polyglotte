using Polyglotte.Core;
using NAudio.Wave;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Billing;
using Polyglotte.Core.Config;
using Polyglotte.Core.Gemini;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Platform;
using Polyglotte.Core.Transcripts;
using Polyglotte.Platform;

namespace Polyglotte.App.Pipelines;

/// <summary>
/// Essai de l'assistant : micro → porte de bruit → voie sortante temporaire → traduction 24 kHz → 48 kHz → casque.
/// Rien ne part vers CABLE Input (Discord n'entend rien). Tout est libéré par <see cref="DisposeAsync"/>.
/// </summary>
internal sealed class TranslationTrial : IAsyncDisposable
{
    private static readonly WaveFormat BusFormat = new(AudioConstants.BusSampleRate, 16, 1);

    private readonly TranslationLane _lane;
    private readonly NoiseGate _gate;
    private readonly SpeechTail _tail;
    private readonly CostMeter _cost;
    private readonly TranscriptAssembler _transcripts = new(LaneId.Outbound, TimeProvider.System, Engine.PauseGap);
    private readonly LatencyCappedWaveProvider _buffer = new(BusFormat, PlaybackBuffers.Translated);
    // Utilisé uniquement depuis la boucle de la voie.
    private readonly PcmConverter _upsample = new(new PcmFormat(AudioConstants.OutputSampleRate, 1, PcmEncoding.Int16), AudioConstants.BusSampleRate);
    private readonly Timer _tick;
    private IMicCapture? _mic;
    private IRenderOutput? _output;
    private int _disposed;

    private TranslationTrial(AppSettings settings, string apiKey)
    {
        _cost = new CostMeter(settings.FreeTier);
        _gate = new NoiseGate(settings.OutboundGate);
        _lane = new TranslationLane(
            LaneId.Outbound, Engine.LaneOptionsFor(settings, settings.OutboundTarget, echo: true),
            () => new GeminiLiveSession(() => new ClientWebSocketTransport(), apiKey, TimeProvider.System), TimeProvider.System);
        _lane.AudioReceived += OnTranslatedAudio;
        _lane.AudioSentDuration += d => _cost.AddSent(LaneId.Outbound, d);
        _lane.AudioReceivedDuration += d => _cost.AddReceived(LaneId.Outbound, d);
        _lane.UsageReported += (i, o) => _cost.AddUsage(LaneId.Outbound, i, o);
        _lane.InputTranscript += _transcripts.AddInput;
        _lane.OutputTranscript += _transcripts.AddOutput;
        _lane.TurnComplete += _transcripts.TurnComplete;
        _lane.TailSent += _transcripts.KeepOpen;
        _tail = new SpeechTail(SpeechTailOptions.Default, TimeProvider.System, _lane.SubmitTail);
        _gate.Closed += _tail.SpeechEnded;
        _lane.Diagnostic += message => Log.Warn("Assistant (essai) : anomalie interne ({Message})", message);
        _lane.StateChanged += state => Log.Info("Assistant (essai) : voie {State} ({Error})", state, _lane.LastError);
        _transcripts.LineUpdated += line => LineChanged?.Invoke(line);
        _transcripts.LineClosed += line => LineChanged?.Invoke(line);
        _tick = new Timer(_ => _transcripts.Tick(), null, TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250));
    }

    public LaneState State => _lane.State;

    public LevelMeter MicLevel { get; } = new();

    public decimal Cost => _cost.SessionCost;

    /// <summary>Phrase en cours ou terminée (thread de fond).</summary>
    public event Action<TranscriptLine>? LineChanged;

    /// <summary>
    /// Ouvre le casque puis le micro et active la voie (connexion à la première parole). Bloquant : hors de
    /// l'interface. Lève si un périphérique manque ; rien n'est alors laissé ouvert.
    /// </summary>
    public static TranslationTrial Start(AppSettings settings, string apiKey, IPlatformServices platform, string micId, string headsetId)
    {
        var trial = new TranslationTrial(settings, apiKey);
        try
        {
            trial.OpenHeadset(platform, headsetId);
            trial.OpenMic(platform, micId);
            trial._lane.EnableAsync().Forget(ex => Log.Error(ex, "Assistant : activation de la voie d'essai impossible"));
            Log.Info("Assistant : essai de traduction démarré");
            return trial;
        }
        catch
        {
            trial.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    private void OpenHeadset(IPlatformServices platform, string headsetId)
    {
        var info = platform.Devices.List().FirstOrDefault(d => !d.IsCapture && d.Id == headsetId)
            ?? throw new InvalidOperationException(Loc.Get("Device.HeadsetMissing"));
        if (!DeviceResolver.IsSafeForSounds(info)) throw new InvalidOperationException(Loc.Get("Device.HeadsetIsCable"));
        IRenderOutput output;
        try { output = platform.OpenRender(headsetId, _buffer, 1f); }
        catch (AudioDeviceUnavailableException) { throw new InvalidOperationException(Loc.Get("Device.HeadsetMissing")); }
        try { output.Start(); }
        catch
        {
            output.Dispose();
            throw;
        }
        _output = output;
    }

    private void OpenMic(IPlatformServices platform, string micId)
    {
        IMicCapture mic;
        try { mic = platform.OpenMic(micId); }
        catch (AudioDeviceUnavailableException) { throw new InvalidOperationException(Loc.Get("Device.MicMissing")); }
        catch (AudioPermissionDeniedException e) { throw new InvalidOperationException(Loc.Get(e.StatusKey)); }
        mic.Level += MicLevel.Set;
        mic.Frame16k += OnFrame;
        try { mic.Start(); }
        catch (AudioPermissionDeniedException e)
        {
            mic.Dispose();
            throw new InvalidOperationException(Loc.Get(e.StatusKey));
        }
        catch
        {
            mic.Dispose();
            throw;
        }
        _mic = mic;
    }

    // Thread de capture du micro.
    private void OnFrame(byte[] frame)
    {
        foreach (var f in _gate.Process(frame))
        {
            _tail.Speech();
            _lane.SubmitSpeech(f);
        }
    }

    // Boucle de la voie.
    private void OnTranslatedAudio(byte[] pcm24)
    {
        var pcm48 = _upsample.Convert(pcm24);
        if (pcm48.Length > 0) _buffer.AddSamples(pcm48, 0, pcm48.Length);
    }

    /// <summary>Ferme micro, casque et session. Bloque jusqu'à quelques secondes : hors de l'interface.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _tick.Dispose(); } catch { }
        _tail.Dispose();
        await Task.Run(() =>
        {
            try { _mic?.Dispose(); } catch (Exception e) { Log.Warn("Assistant : fermeture du micro : {Message}", e.Message); }
            try { _output?.Dispose(); } catch (Exception e) { Log.Warn("Assistant : fermeture du casque : {Message}", e.Message); }
        }).ConfigureAwait(false);
        _lane.AudioReceived -= OnTranslatedAudio;
        try { await _lane.DisableAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (Exception e) { Log.Warn("Assistant : arrêt de la voie : {Message}", e.Message); }
        try { await _lane.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (Exception e) { Log.Warn("Assistant : libération de la voie : {Message}", e.Message); }
        Log.Info("Assistant : essai de traduction arrêté (coût : {Cost} $)", Cost);
    }
}
