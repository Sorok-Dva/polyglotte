using System.Runtime.InteropServices;
using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// macOS, « Voix originales » sous 100 % : rejoue dans le casque, au volume réglé, l'audio de Discord capturé par le
/// tap. La sortie est ouverte d'abord (au format des blocs du tap encore non coupé) ; la capture ne coupe Discord que
/// lorsqu'elle joue (<see cref="MuteAllowed"/>, règle de <see cref="ReplayHealth"/>) et le rétablit si elle tombe.
/// Tampon plafonné à 0,2 s. Jamais vers un câble virtuel ni un agrégat qui pourrait en contenir un
/// (<see cref="DeviceResolver.IsSafeForSounds"/>). Ouvertures et fermetures sur une file ordonnée du pool, jamais sur
/// le thread de capture ni sur un thread temps réel.
/// </summary>
internal sealed class MacOriginalReplay : IDisposable
{
    private static readonly TimeSpan MaxBuffered = TimeSpan.FromSeconds(0.2);

    private readonly Func<string?> _headsetId;
    private readonly MacDeviceCatalog _catalog;
    private readonly SerialPoster _worker = new();
    private readonly object _gate = new(); // ouvertures et fermetures
    private readonly object _healthLock = new(); // très court : lu par la capture et à chaque bloc
    private readonly ReplayHealth _health = new();
    private volatile LatencyCappedWaveProvider? _buffer; // non nul pendant qu'une sortie joue
    private volatile MacRenderOutput? _output; // écrit sous _gate ; lu sans verrou pour le volume
    private volatile bool _wanted;
    private volatile bool _feeding;
    private volatile float _volume = 1f;
    private long _lastFormat; // (fréquence << 8) | canaux du dernier bloc du tap, 0 : inconnu
    private int _openRequested;
    // Sous _gate :
    private (int Rate, int Channels) _format;
    private Timer? _retryTimer;
    private string? _lastProblem;
    private bool _disposed;

    /// <param name="headsetId">Casque choisi, relu à chaque ouverture (null : casque absent).</param>
    public MacOriginalReplay(Func<string?> headsetId, MacDeviceCatalog catalog)
    {
        _headsetId = headsetId;
        _catalog = catalog;
    }

    /// <summary>La relecture vient de démarrer ou de tomber. Levé sur le pool, hors de tout verrou.</summary>
    public event Action? HealthChanged;

    /// <summary>Volume de relecture (0..1). Tout thread, sans verrou (l'interface ne bloque jamais sur Core Audio).</summary>
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = OriginalVoices.Normalize(value);
            if (_output is { } output) output.Volume = _volume;
        }
    }

    /// <summary>Baisse demandée : la sortie est ouverte (et rouverte après une panne) tant que c'est vrai. Non bloquant.</summary>
    public bool Wanted
    {
        get => _wanted;
        set
        {
            _wanted = value;
            if (value) RequestOpen(Volatile.Read(ref _lastFormat));
            else _worker.Post(Stop);
        }
    }

    /// <summary>Le tap ouvert coupe Discord : l'audio capturé part dans la relecture. Tout thread.</summary>
    public bool Feeding
    {
        get => _feeding;
        set => _feeding = value;
    }

    /// <summary>Discord peut-il être (ou rester) coupé ? Seulement si la relecture joue (ou pendant la grâce).</summary>
    public bool MuteAllowed(bool tapMuted)
    {
        lock (_healthLock) return _wanted && _health.MuteAllowed(tapMuted, DateTime.UtcNow);
    }

    /// <summary>Temps de grâce restant avant de rétablir Discord (relecture tombée), ou null.</summary>
    public TimeSpan? GraceRemaining
    {
        get { lock (_healthLock) return _health.GraceRemaining(DateTime.UtcNow); }
    }

    /// <summary>Thread de la file de capture : audio du tap (float32 entrelacé). Ne bloque pas.</summary>
    public void Push(ReadOnlySpan<float> samples, int channels, double sampleRate)
    {
        if (channels < 1 || samples.IsEmpty) return;
        var rate = (int)Math.Round(sampleRate);
        var outChannels = Math.Min(channels, 2);
        var packed = ((long)rate << 8) | (uint)outChannels;
        Volatile.Write(ref _lastFormat, packed);
        if (!_wanted) return;
        var buffer = _buffer;
        if (buffer is null || buffer.WaveFormat.SampleRate != rate || buffer.WaveFormat.Channels != outChannels)
        {
            RequestOpen(packed);
            return;
        }
        if (!_feeding) return; // Discord n'est pas coupé : on ne le double pas
        var bytes = ToReplayBytes(samples, channels);
        buffer.AddSamples(bytes, 0, bytes.Length);
    }

    /// <summary>Échantillons du tap en octets float32 pour la relecture : 1 ou 2 canaux gardés tels quels, sinon les 2 premiers.</summary>
    internal static byte[] ToReplayBytes(ReadOnlySpan<float> samples, int channels)
    {
        if (channels <= 2) return MemoryMarshal.AsBytes(samples).ToArray();
        var frames = samples.Length / channels;
        var stereo = new float[frames * 2];
        for (var f = 0; f < frames; f++)
        {
            stereo[2 * f] = samples[f * channels];
            stereo[2 * f + 1] = samples[f * channels + 1];
        }
        return MemoryMarshal.AsBytes(stereo.AsSpan()).ToArray();
    }

    // Tout thread. Une seule demande en file ; rien pendant le délai entre deux essais (sauf changement de format d'une
    // sortie qui joue).
    private void RequestOpen(long packed)
    {
        if (packed == 0 || !_wanted) return;
        if (_buffer is null)
        {
            lock (_healthLock)
            {
                if (!_health.CanTryOpen(DateTime.UtcNow)) return;
            }
        }
        if (Interlocked.Exchange(ref _openRequested, 1) != 0) return;
        _worker.Post(() => Open(((int)(packed >> 8), (int)(packed & 0xFF))));
    }

    // File ordonnée du pool.
    private void Open((int Rate, int Channels) format)
    {
        var changed = false;
        lock (_gate)
        {
            Volatile.Write(ref _openRequested, 0);
            if (_disposed || !_wanted) return;
            if (_output is not null && _format == format) return;
            var wasPlaying = _output is not null;
            CloseOutput();
            try
            {
                var id = _headsetId() ?? throw new AudioDeviceUnavailableException("casque introuvable");
                var device = _catalog.Find(id, capture: false) ?? throw new AudioDeviceUnavailableException("casque introuvable");
                if (!DeviceResolver.IsSafeForSounds(device))
                    throw new InvalidOperationException($"jamais de relecture vers le câble virtuel ({device.Name})");
                var buffer = new LatencyCappedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(format.Rate, format.Channels), MaxBuffered);
                var output = new MacRenderOutput(id, buffer, _volume);
                output.Lost += message => _worker.Post(() => OnLost(output, message));
                try { output.Start(); }
                catch { output.Dispose(); throw; }
                _output = output;
                output.Volume = _volume; // réglage changé pendant l'ouverture
                _format = format;
                _buffer = buffer;
                lock (_healthLock) _health.Started();
                changed = !wasPlaying;
                Report(null, $"Voix originales : relecture dans le casque ({device.Name}, {format.Rate} Hz, {format.Channels} canaux).");
            }
            catch (Exception e)
            {
                lock (_healthLock) _health.Failed(DateTime.UtcNow);
                ScheduleRetry();
                changed = true;
                Report("failed", $"Voix originales : relecture impossible ({e.Message}) ; Discord n'est pas coupé, nouvel essai dans {ReplayHealth.RetryDelay.TotalSeconds:0} s.");
            }
        }
        if (changed) RaiseHealthChanged();
    }

    private void OnLost(MacRenderOutput output, string message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_output, output)) return;
            CloseOutput();
            lock (_healthLock) _health.Failed(DateTime.UtcNow);
            ScheduleRetry();
            Report("lost", $"Voix originales : {message} ; Discord est rétabli si la relecture ne revient pas.");
        }
        RaiseHealthChanged();
    }

    private void Stop()
    {
        lock (_gate)
        {
            if (_wanted) return; // redemandée entre-temps
            CloseOutput();
            _retryTimer?.Dispose();
            _retryTimer = null;
            lock (_healthLock) _health.Stopped();
        }
        RaiseHealthChanged();
    }

    // Sous _gate.
    private void ScheduleRetry()
    {
        _retryTimer?.Dispose();
        _retryTimer = _disposed ? null : new Timer(_ => RequestOpen(Volatile.Read(ref _lastFormat)), null,
            ReplayHealth.RetryDelay + TimeSpan.FromMilliseconds(50), Timeout.InfiniteTimeSpan);
    }

    // Sous _gate, hors de tout rappel natif : la fermeture attend le rappel de rendu en cours.
    private void CloseOutput()
    {
        _buffer = null;
        var output = _output;
        _output = null;
        output?.Dispose();
    }

    private void RaiseHealthChanged()
    {
        try { HealthChanged?.Invoke(); }
        catch (Exception e) { MacDiagnostics.Warn($"Voix originales : {e.Message}"); }
    }

    private void Report(string? state, string message)
    {
        if ((state ?? "ok") == _lastProblem) return;
        _lastProblem = state ?? "ok";
        MacDiagnostics.Warn(message);
    }

    /// <summary>Ferme la sortie (bloque le temps de l'arrêt de Core Audio) : hors de l'interface.</summary>
    public void Dispose()
    {
        _wanted = false;
        lock (_gate)
        {
            _disposed = true;
            _retryTimer?.Dispose();
            _retryTimer = null;
            CloseOutput();
        }
    }
}
