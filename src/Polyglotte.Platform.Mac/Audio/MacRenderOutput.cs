using System.Runtime.InteropServices;
using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// Sortie vers un périphérique explicite (AUHAL, pa_out_open) au format de la source (PCM 16 bits ou float32, 1 ou 2
/// canaux, sa fréquence) : Core Audio convertit vers le format du périphérique. Le rappel de rendu (thread temps réel)
/// lit la source dans un tampon préalloué et la convertit en float × volume, sans allocation.
/// </summary>
internal sealed unsafe class MacRenderOutput : IRenderOutput
{
    /// <summary>Trames lues par passe ; les demandes plus grandes sont servies en plusieurs passes.</summary>
    private const int ChunkFrames = 4096;

    private readonly string _uid;
    private readonly IWaveProvider _source;
    private readonly int _channels;
    private readonly bool _isFloat;
    private readonly byte[] _scratch;
    private readonly CallbackContext _context;
    private readonly object _gate = new();
    private IntPtr _handle;
    private volatile float _volume;
    private int _disposed;
    private int _closeFailed;

    /// <exception cref="NotSupportedException">Format de source autre que PCM 16 bits ou float32, 1 ou 2 canaux.</exception>
    public MacRenderOutput(string uid, IWaveProvider source, float volume)
    {
        var format = source.WaveFormat;
        _isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32;
        var isPcm16 = format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample == 16;
        if (!(_isFloat || isPcm16) || format.Channels is < 1 or > 2)
            throw new NotSupportedException($"Format de sortie non pris en charge : {format}.");
        _uid = uid;
        _source = source;
        _channels = format.Channels;
        _volume = volume;
        _scratch = new byte[ChunkFrames * _channels * (_isFloat ? 4 : 2)];
        _context = new CallbackContext(this, "Sortie audio");
    }

    /// <summary>Levé sur un thread du pool (jamais sur un thread natif) : un gestionnaire peut appeler Dispose.</summary>
    public event Action<string>? Lost;

    public float Volume
    {
        get => _volume;
        set => _volume = value;
    }

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (_handle != IntPtr.Zero) return;
            var handle = PaNative.OutOpen(_uid, _source.WaveFormat.SampleRate, _channels, &OnPull, &OnEvent, _context.Pointer, out var error);
            if (handle == IntPtr.Zero)
            {
                var detail = PaNative.LastError();
                throw error == PaNative.ErrDeviceNotFound
                    ? new AudioDeviceUnavailableException($"Sortie audio introuvable ({_uid}).")
                    : new InvalidOperationException($"Ouverture de la sortie audio impossible : {PaNative.Describe(error, detail)}.");
            }
            _handle = handle;
        }
    }

    // Thread temps réel de Core Audio : le tampon est déjà à zéro (silence si on n'écrit rien).
    private void Fill(Span<float> destination)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var volume = _volume;
        var bytesPerSample = _isFloat ? 4 : 2;
        var written = 0;
        while (written < destination.Length)
        {
            var samples = Math.Min(destination.Length - written, _scratch.Length / bytesPerSample);
            var wanted = samples * bytesPerSample;
            var read = _source.Read(_scratch, 0, wanted);
            if (read <= 0) return;
            var bytes = _scratch.AsSpan(0, read);
            written += _isFloat
                ? SampleConversion.Float32ToFloat(bytes, destination[written..], volume)
                : SampleConversion.Int16ToFloat(bytes, destination[written..], volume);
            if (read < wanted) return; // fin de la source
        }
    }

    [UnmanagedCallersOnly]
    private static void OnPull(IntPtr ctx, float* buffer, int frames, int channels)
    {
        try
        {
            if (buffer is null || frames <= 0 || CallbackContext.Target<MacRenderOutput>(ctx) is not { } output) return;
            if (channels != output._channels) return; // impossible (format donné à l'ouverture) : silence
            output.Fill(new Span<float>(buffer, frames * channels));
        }
        catch
        {
            // Rien ne doit traverser la frontière native.
        }
    }

    [UnmanagedCallersOnly]
    private static void OnEvent(IntPtr ctx, int evt, byte* message)
    {
        try
        {
            if (evt != PaNative.EventDeviceLost || CallbackContext.Target<MacRenderOutput>(ctx) is not { } output) return;
            var text = $"La sortie audio n'est plus disponible : {PaNative.Message(message)}";
            // Jamais de fermeture depuis un rappel : le gestionnaire (qui ferme la sortie) tourne sur le pool.
            ThreadPool.UnsafeQueueUserWorkItem(static s => s.output.RaiseLost(s.text), (output, text), false);
        }
        catch
        {
            // Rien ne doit traverser la frontière native.
        }
    }

    private void RaiseLost(string message)
    {
        if (Volatile.Read(ref _disposed) == 0) Lost?.Invoke(message);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        IntPtr handle;
        lock (_gate)
        {
            handle = _handle;
            _handle = IntPtr.Zero;
        }
        if (handle != IntPtr.Zero)
        {
            // Hors verrou : la fermeture attend le rappel de rendu en cours.
            var rc = PaNative.OutClose(handle);
            if (rc != PaNative.Ok)
            {
                Interlocked.Exchange(ref _closeFailed, 1);
                _context.KeepForever($"fermeture de la sortie : {PaNative.Describe(rc, PaNative.LastError())}");
            }
        }
        if (Volatile.Read(ref _closeFailed) == 0) _context.Free();
    }
}
