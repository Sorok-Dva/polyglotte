using System.Runtime.InteropServices;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// Capture du micro (AUHAL sur un périphérique explicite, pa_mic_open) : float32 entrelacé à la fréquence et au nombre
/// de canaux du périphérique, converti (PcmConverter) en trames 16 kHz de 100 ms, bus 48 kHz mono et niveau, comme
/// sous Windows. Les conversions et les événements se font sur le thread de la file de capture, jamais sur le thread
/// temps réel de Core Audio.
/// </summary>
internal sealed unsafe class MacMicCapture : IMicCapture
{
    private readonly string _uid;
    private readonly CallbackContext _context;
    private readonly object _gate = new();
    private IntPtr _handle;
    private volatile CaptureQueue? _queue;
    private int _disposed;
    private int _closeFailed;

    // Thread de la file uniquement.
    private (int Rate, int Channels) _format;
    private PcmConverter? _to16k;
    private PcmConverter? _to48k;
    private readonly FrameChunker _chunker = new(AudioConstants.InputFrameBytes);

    public MacMicCapture(string uid)
    {
        _uid = uid;
        _context = new CallbackContext(this, "Micro");
    }

    /// <summary>Levé sur le thread de la file de capture ; nouveau tableau par trame.</summary>
    public event Action<byte[]>? Frame16k;
    /// <summary>Levé sur le thread de la file de capture.</summary>
    public event Action<byte[]>? Bus48k;
    /// <summary>Levé sur le thread de la file de capture.</summary>
    public event Action<double>? Level;
    /// <summary>Levé sur un thread du pool (jamais sur un thread natif) : un gestionnaire peut appeler Dispose/Stop.</summary>
    public event Action<string>? Lost;

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (_handle != IntPtr.Zero) return;
            var queue = new CaptureQueue("Micro (Core Audio)", OnBlock);
            _queue = queue; // avant l'ouverture : les premiers blocs arrivent dès le démarrage
            var handle = PaNative.MicOpen(_uid, &OnAudio, &OnEvent, _context.Pointer, out var error);
            if (handle == IntPtr.Zero)
            {
                var detail = PaNative.LastError();
                _queue = null;
                queue.Dispose();
                throw error switch
                {
                    PaNative.ErrDeviceNotFound => new AudioDeviceUnavailableException($"Micro introuvable ({_uid})."),
                    PaNative.ErrPermissionDenied => new AudioPermissionDeniedException(
                        PlatformProblemKeys.MicPermissionDenied, "Accès au micro refusé (Réglages Système › Confidentialité et sécurité › Micro)."),
                    _ => new InvalidOperationException($"Ouverture du micro impossible : {PaNative.Describe(error, detail)}."),
                };
            }
            _handle = handle;
        }
    }

    public void Stop()
    {
        IntPtr handle;
        CaptureQueue? queue;
        lock (_gate)
        {
            handle = _handle;
            queue = _queue;
            _handle = IntPtr.Zero;
            _queue = null;
        }
        if (handle == IntPtr.Zero) return;
        // Hors verrou : la fermeture attend le rappel audio en cours.
        var rc = PaNative.MicClose(handle);
        if (rc != PaNative.Ok)
        {
            Interlocked.Exchange(ref _closeFailed, 1);
            _context.KeepForever($"fermeture du micro : {PaNative.Describe(rc, PaNative.LastError())}");
        }
        queue?.Dispose();
    }

    // Thread de la file de capture.
    private void OnBlock(ReadOnlyMemory<float> samples, int channels, double sampleRate)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var rate = (int)Math.Round(sampleRate);
        if (_to16k is null || _format != (rate, channels))
        {
            // Premier bloc, ou format changé : nouveaux convertisseurs (la bibliothèque signale aussi une perte).
            var format = new PcmFormat(rate, channels, PcmEncoding.Float32);
            _to16k = new PcmConverter(format, AudioConstants.InputSampleRate);
            _to48k = new PcmConverter(format, AudioConstants.BusSampleRate);
            _format = (rate, channels);
        }
        var bytes = MemoryMarshal.AsBytes(samples.Span);

        var bus = _to48k!.Convert(bytes);
        if (bus.Length > 0) Bus48k?.Invoke(bus);

        var pcm16 = _to16k.Convert(bytes);
        if (pcm16.Length == 0) return;
        foreach (var frame in _chunker.Push(pcm16))
        {
            Level?.Invoke(Levels.RmsDbfs(frame));
            Frame16k?.Invoke(frame); // nouveau tableau par trame : le consommateur peut le conserver
        }
    }

    [UnmanagedCallersOnly]
    private static void OnAudio(IntPtr ctx, float* samples, int frames, int channels, double sampleRate)
    {
        try
        {
            if (CallbackContext.Target<MacMicCapture>(ctx) is { } mic) mic._queue?.Push(samples, frames, channels, sampleRate);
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
            if (evt != PaNative.EventDeviceLost || CallbackContext.Target<MacMicCapture>(ctx) is not { } mic) return;
            var text = $"Le micro n'est plus disponible : {PaNative.Message(message)}";
            // Jamais de fermeture depuis un rappel : le gestionnaire (qui ferme le micro) tourne sur le pool.
            ThreadPool.UnsafeQueueUserWorkItem(static s => s.mic.RaiseLost(s.text), (mic, text), false);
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
        Stop();
        if (Volatile.Read(ref _closeFailed) == 0) _context.Free();
    }
}
