using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Metrics;
using Polyglotte.Core.Modes;
using Polyglotte.Platform;

namespace Polyglotte.App.Pipelines;

/// <summary>
/// Ma voix : micro → porte de bruit → voie sortante (seulement si le mode demandé est Traduire, même pendant un
/// repli, pour que la voie puisse se rétablir), suivie d'une queue de silence (<see cref="SpeechTail"/>) pour que les
/// derniers mots sortent sans attendre la phrase suivante. Micro 48 kHz → tampon <c>direct</c> ; traduction 24 kHz → 48 kHz →
/// tampon <c>translated</c> ; l'aiguillage par mode alimente CABLE Input. En Traduire, la voix brute n'est jamais lue.
/// </summary>
internal sealed class OutboundPipeline : IDisposable
{
    private static readonly WaveFormat BusFormat = new(AudioConstants.BusSampleRate, 16, 1);

    private readonly IPlatformServices _platform;
    private readonly TranslationLane _lane;
    private readonly VoiceModeController _controller;
    private readonly LatencyTracker _latency;
    private readonly NoiseGate _gate;
    private readonly SpeechTail _tail;
    private readonly LatencyCappedWaveProvider _direct = new(BusFormat, PlaybackBuffers.Direct);
    private readonly LatencyCappedWaveProvider _translated = new(BusFormat, PlaybackBuffers.Translated);
    // Utilisé uniquement depuis la boucle de la voie (un seul thread à la fois).
    private readonly PcmConverter _upsample = new(new PcmFormat(AudioConstants.OutputSampleRate, 1, PcmEncoding.Int16), AudioConstants.BusSampleRate);

    public OutboundPipeline(
        AppSettings settings, IPlatformServices platform, TranslationLane lane, VoiceModeController controller, LatencyTracker latency,
        Action onDeviceLost)
    {
        _platform = platform;
        _lane = lane;
        _controller = controller;
        _latency = latency;
        _gate = new NoiseGate(settings.OutboundGate);
        _gate.Opened += OnGateOpened;
        _tail = new SpeechTail(SpeechTailOptions.Default, TimeProvider.System, OnTailFrame);
        _gate.Closed += _tail.SpeechEnded;
        Switch = new ModeSwitchProvider(_translated, _direct);
        Drops = [("traduit", new DropMonitor(_translated)), ("direct", new DropMonitor(_direct))];
        Mic = new DeviceSlot("Micro", "Device.MicMissing", "Device.MicInaccessible", d => DeviceChoice.Mic(settings, d), OpenMic, onDeviceLost);
        Cable = new DeviceSlot("CABLE Input", "Device.CableMissing", "Device.CableInaccessible", d => DeviceChoice.Cable(settings, d), OpenCable, onDeviceLost);
        _lane.AudioReceived += OnTranslatedAudio;
    }

    public ModeSwitchProvider Switch { get; }
    public DeviceSlot Mic { get; }
    public DeviceSlot Cable { get; }
    public LevelMeter MicLevel { get; } = new();

    /// <summary>Pertes par débordement de chaque tampon (journal périodique).</summary>
    public IReadOnlyList<(string Name, DropMonitor Monitor)> Drops { get; }

    private IDisposable OpenMic(string deviceId, Action<IDisposable, string> lost)
    {
        var mic = _platform.OpenMic(deviceId);
        mic.Frame16k += OnFrame;
        mic.Bus48k += OnBus;
        mic.Level += MicLevel.Set;
        mic.Lost += message => lost(mic, message);
        try { mic.Start(); }
        catch { mic.Dispose(); throw; }
        return mic;
    }

    private IDisposable OpenCable(string deviceId, Action<IDisposable, string> lost)
    {
        var output = _platform.OpenRender(deviceId, Switch, 1f);
        output.Lost += message => lost(output, message);
        try { output.Start(); }
        catch { output.Dispose(); throw; }
        return output;
    }

    // Thread de capture du micro.
    private void OnFrame(byte[] frame)
    {
        var frames = _gate.Process(frame);
        if (frames.Count == 0) return;
        if (_controller.Requested != VoiceMode.Translate)
        {
            _tail.Cancel();
            return;
        }
        foreach (var f in frames)
        {
            _tail.Speech();
            _lane.SubmitSpeech(f);
        }
    }

    // Minuterie de la queue (ou thread de capture, à la fermeture de la porte) : silence borné, jamais hors de Traduire.
    private void OnTailFrame(byte[] silence)
    {
        if (_controller.Requested == VoiceMode.Translate) _lane.SubmitTail(silence);
    }

    private void OnGateOpened()
    {
        if (_controller.Requested == VoiceMode.Translate) _latency.SpeechStarted();
    }

    // Un tampon n'est rempli que dans son mode : sinon personne ne le lit, il déborderait et le journal
    // compterait de fausses pertes (le changement de mode vide de toute façon les deux tampons).
    private void OnBus(byte[] pcm48)
    {
        if (Switch.Mode == VoiceMode.Direct) _direct.AddSamples(pcm48, 0, pcm48.Length);
    }

    // Boucle de la voie sortante : ne pas bloquer.
    private void OnTranslatedAudio(byte[] pcm24)
    {
        _latency.AudioReceived(Levels.RmsDbfs(pcm24));
        var pcm48 = _upsample.Convert(pcm24); // toujours converti : l'état du rééchantillonneur reste continu
        if (pcm48.Length > 0 && Switch.Mode == VoiceMode.Translate) _translated.AddSamples(pcm48, 0, pcm48.Length);
    }

    public void Dispose()
    {
        _lane.AudioReceived -= OnTranslatedAudio;
        _tail.Dispose();
        Mic.Dispose();
        Cable.Dispose();
    }
}
