using System.Runtime.InteropServices;
using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// macOS, « Voix originales » sous 100 % : le tap coupe Discord, et l'audio capturé est rejoué ici dans le casque au
/// volume réglé. Tampon plafonné à 0,2 s (au-delà, le plus ancien est jeté : pas de dérive de latence). La sortie
/// n'est jamais un câble virtuel ni un agrégat qui pourrait en contenir un (<see cref="DeviceResolver.IsSafeForSounds"/>).
/// Ouvertures et fermetures sur une file ordonnée du pool, jamais sur le thread de capture ni sur un thread temps réel.
/// </summary>
internal sealed class MacOriginalReplay : IDisposable
{
    private static readonly TimeSpan MaxBuffered = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private readonly Func<string?> _headsetId;
    private readonly MacDeviceCatalog _catalog;
    private readonly SerialPoster _worker = new();
    private readonly object _gate = new();
    private volatile LatencyCappedWaveProvider? _buffer; // non nul pendant qu'une sortie joue
    private volatile bool _active;
    private volatile float _volume = 1f;
    private int _openRequested;
    private volatile MacRenderOutput? _output; // écrit sous _gate ; lu sans verrou pour le volume
    // Sous _gate :
    private (int Rate, int Channels) _format;
    private DateTime _retryAfter;
    private string? _lastProblem;
    private bool _disposed;

    /// <param name="headsetId">Casque choisi, relu à chaque ouverture (null : casque absent).</param>
    public MacOriginalReplay(Func<string?> headsetId, MacDeviceCatalog catalog)
    {
        _headsetId = headsetId;
        _catalog = catalog;
    }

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

    /// <summary>Vrai tant que le tap ouvert coupe Discord : il faut le rejouer. Tout thread, non bloquant.</summary>
    public bool Active
    {
        get => _active;
        set
        {
            _active = value;
            if (!value) _worker.Post(() => { lock (_gate) Close(); });
        }
    }

    /// <summary>Thread de la file de capture : audio du tap (float32 entrelacé). Ne bloque pas.</summary>
    public void Push(ReadOnlySpan<float> samples, int channels, double sampleRate)
    {
        if (!_active || channels < 1 || samples.IsEmpty) return;
        var format = ((int)Math.Round(sampleRate), Math.Min(channels, 2));
        var buffer = _buffer;
        if (buffer is null || buffer.WaveFormat.SampleRate != format.Item1 || buffer.WaveFormat.Channels != format.Item2)
        {
            if (Interlocked.Exchange(ref _openRequested, 1) == 0) _worker.Post(() => Open(format));
            return;
        }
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

    // File ordonnée du pool.
    private void Open((int Rate, int Channels) format)
    {
        lock (_gate)
        {
            Volatile.Write(ref _openRequested, 0);
            if (_disposed || !_active) return;
            if (_output is not null && _format == format) return;
            if (DateTime.UtcNow < _retryAfter) return;
            Close();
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
                Report(null, $"Voix originales : relecture dans le casque ({device.Name}, {format.Rate} Hz, {format.Channels} canaux).");
            }
            catch (Exception e)
            {
                _retryAfter = DateTime.UtcNow + RetryDelay;
                Report("failed", $"Voix originales : relecture impossible ({e.Message}) ; nouvel essai dans {RetryDelay.TotalSeconds:0} s.");
            }
        }
    }

    private void OnLost(MacRenderOutput output, string message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_output, output)) return;
            Close();
            _retryAfter = DateTime.UtcNow + RetryDelay;
            Report("lost", $"Voix originales : {message}");
        }
    }

    // Sous _gate, hors de tout rappel natif : la fermeture attend le rappel de rendu en cours.
    private void Close()
    {
        _buffer = null;
        var output = _output;
        _output = null;
        output?.Dispose();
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
        _active = false;
        lock (_gate)
        {
            _disposed = true;
            Close();
        }
    }
}
