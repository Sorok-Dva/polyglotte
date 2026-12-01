using NAudio.Wave;
using Polyglotte.App.Logging;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;
using Polyglotte.Core.Lanes;
using Polyglotte.Platform;

namespace Polyglotte.App.Pipelines;

/// <summary>
/// Les autres : audio de Discord (seulement son arbre de processus) → porte de bruit → voie entrante, suivie d'une
/// queue de silence (<see cref="SpeechTail"/> ; Discord ne livre plus rien quand il se tait, la queue part alors après
/// son délai d'arrêt du flux).
/// Si le doublage est activé : traduction 24 kHz → 48 kHz → tampon plafonné → casque, au volume réglé.
/// « Voix originales » : volume auquel l'utilisateur entend Discord, réglé par la capture
/// (<see cref="IAppAudioCapture.SetOriginalVolume"/>) et restauré à la libération ; la traduction reçoit toujours la
/// voix entière.
/// </summary>
internal sealed class InboundPipeline : IDisposable
{
    private static readonly WaveFormat BusFormat = new(AudioConstants.BusSampleRate, 16, 1);

    private readonly IPlatformServices _platform;
    private readonly TranslationLane _lane;
    private readonly NoiseGate _gate;
    private readonly SpeechTail _tail;
    private readonly IAppAudioCapture _discord;
    private readonly LatencyCappedWaveProvider? _dubBuffer;
    private readonly PcmConverter? _dubUpsample;
    private volatile IRenderOutput? _dubOutput;
    private float _dubVolume;
    private float _originalVolume;
    private volatile bool _attached;

    /// <param name="originalVoices">De quoi régler le volume des voix originales (null : Discord n'est jamais touché).</param>
    public InboundPipeline(
        AppSettings settings, IPlatformServices platform, TranslationLane lane, Action onDeviceLost, OriginalVoicesHost? originalVoices = null)
    {
        _platform = platform;
        _lane = lane;
        _gate = new NoiseGate(settings.InboundGate);
        _tail = new SpeechTail(SpeechTailOptions.Default, TimeProvider.System, lane.SubmitTail);
        _gate.Closed += _tail.SpeechEnded;
        _dubVolume = Math.Clamp(settings.DubVolume, 0f, 1f);
        _originalVolume = OriginalVoices.Normalize(settings.OriginalVoicesVolume);
        _discord = platform.CreateDiscordCapture(originalVoices);
        _discord.Frame16k += OnFrame;
        _discord.Level += DiscordLevel.Set;
        _discord.AttachedChanged += OnAttachedChanged;

        if (settings.DubEnabled)
        {
            _dubBuffer = new LatencyCappedWaveProvider(BusFormat, PlaybackBuffers.Dub);
            Drops = [("doublage", new DropMonitor(_dubBuffer))];
            _dubUpsample = new PcmConverter(new PcmFormat(AudioConstants.OutputSampleRate, 1, PcmEncoding.Int16), AudioConstants.BusSampleRate);
            Dub = new DeviceSlot("Casque (doublage)", "Device.HeadsetMissing", "Device.HeadsetInaccessible", d => DeviceChoice.Headset(settings, d, DeviceChoice.HeadsetDefaults(platform.Devices)), OpenDub, onDeviceLost);
            _lane.AudioReceived += OnTranslatedAudio;
        }
    }

    public LevelMeter DiscordLevel { get; } = new();

    /// <summary>Pertes par débordement du tampon de doublage (vide si le doublage est désactivé).</summary>
    public IReadOnlyList<(string Name, DropMonitor Monitor)> Drops { get; } = [];

    public bool DiscordAttached => _attached;

    /// <summary>Clé du texte d'un problème d'accès à Discord (macOS : autorisation de capture refusée…), ou null.</summary>
    public string? DiscordProblem => _discord.ProblemKey;

    /// <summary>Sortie du doublage, ou null s'il est désactivé.</summary>
    public DeviceSlot? Dub { get; }

    public float DubVolume
    {
        get => Volatile.Read(ref _dubVolume);
        set
        {
            var v = Math.Clamp(value, 0f, 1f);
            Volatile.Write(ref _dubVolume, v);
            if (_dubOutput is { } output) output.Volume = v;
        }
    }

    /// <summary>Volume des voix originales de Discord (0..1), appliqué à chaud. Tout thread.</summary>
    public float OriginalVoicesVolume
    {
        get => Volatile.Read(ref _originalVolume);
        set
        {
            var v = OriginalVoices.Normalize(value);
            Volatile.Write(ref _originalVolume, v);
            _discord.SetOriginalVolume(v);
        }
    }

    /// <summary>Applique le volume des voix originales, puis commence la recherche de Discord (après abonnement).</summary>
    public void Start()
    {
        var original = OriginalVoicesVolume;
        if (original < 1f)
        {
            Log.Info("Voix originales de Discord à {Percent} %", (int)Math.Round(original * 100));
            _discord.SetOriginalVolume(original);
        }
        _discord.Start();
    }

    private IDisposable OpenDub(string deviceId, Action<IDisposable, string> lost)
    {
        var output = _platform.OpenRender(deviceId, _dubBuffer!, DubVolume);
        output.Lost += message => lost(output, message);
        try { output.Start(); }
        catch { output.Dispose(); throw; }
        _dubOutput = output;
        return output;
    }

    // Thread de capture de Discord : ne jamais y libérer la capture.
    private void OnFrame(byte[] frame)
    {
        foreach (var f in _gate.Process(frame))
        {
            _tail.Speech();
            _lane.SubmitSpeech(f);
        }
    }

    private void OnAttachedChanged(bool attached)
    {
        _attached = attached;
        Log.Info(attached ? "Discord détecté : capture attachée" : "Discord perdu : capture détachée");
    }

    // Boucle de la voie entrante.
    private void OnTranslatedAudio(byte[] pcm24)
    {
        var pcm48 = _dubUpsample!.Convert(pcm24);
        if (pcm48.Length > 0) _dubBuffer!.AddSamples(pcm48, 0, pcm48.Length);
    }

    /// <summary>Bloque jusqu'à 3 s (arrêt de la capture) : à appeler hors de l'interface et des threads audio.</summary>
    public void Dispose()
    {
        _lane.AudioReceived -= OnTranslatedAudio;
        _discord.Dispose();
        _tail.Dispose();
        _dubOutput = null;
        Dub?.Dispose();
    }
}
