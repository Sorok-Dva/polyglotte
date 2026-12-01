using Polyglotte.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Platform;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>Capture du micro (WASAPI partagé) : trames 16 kHz de 100 ms, bus 48 kHz mono et niveau.</summary>
public sealed class MicCapture : IMicCapture
{
    private readonly MMDevice _device;
    private readonly bool _ownsDevice;
    private WasapiCapture? _capture;
    private PcmConverter? _to16k;
    private PcmConverter? _to48k;
    private FrameChunker? _chunker;
    private readonly object _gate = new();
    private int _disposed;

    /// <param name="ownsDevice">Vrai : le périphérique est libéré avec la capture (après son arrêt).</param>
    public MicCapture(MMDevice device, bool ownsDevice = false)
    {
        _device = device;
        _ownsDevice = ownsDevice;
    }

    /// <summary>Levé sur le thread de capture WASAPI.</summary>
    public event Action<byte[]>? Frame16k;
    /// <summary>Levé sur le thread de capture WASAPI.</summary>
    public event Action<byte[]>? Bus48k;
    /// <summary>Levé sur le thread de capture WASAPI.</summary>
    public event Action<double>? Level;
    /// <summary>Levé sur un thread du pool (jamais sur le thread WASAPI) : un gestionnaire peut donc appeler Dispose/Stop.</summary>
    public event Action<string>? Lost;

    public void Start()
    {
        lock (_gate) StartLocked();
    }

    private void StartLocked()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_capture is not null) return;

        var capture = new WasapiCapture(_device);
        try
        {
            var wf = capture.WaveFormat;
            if (wf.Encoding == WaveFormatEncoding.Extensible) wf = ((WaveFormatExtensible)wf).ToStandardWaveFormat();
            PcmEncoding encoding;
            if (wf.Encoding == WaveFormatEncoding.IeeeFloat && wf.BitsPerSample == 32) encoding = PcmEncoding.Float32;
            else if (wf.Encoding == WaveFormatEncoding.Pcm && wf.BitsPerSample == 16) encoding = PcmEncoding.Int16;
            else throw new NotSupportedException($"Format du micro non pris en charge : {wf}.");

            var format = new PcmFormat(wf.SampleRate, wf.Channels, encoding);
            _to16k = new PcmConverter(format, AudioConstants.InputSampleRate);
            _to48k = new PcmConverter(format, AudioConstants.BusSampleRate);
            _chunker = new FrameChunker(AudioConstants.InputFrameBytes);
            capture.DataAvailable += OnData;
            capture.RecordingStopped += OnStopped;
            capture.StartRecording();
        }
        catch
        {
            capture.Dispose();
            throw;
        }
        _capture = capture;
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || Volatile.Read(ref _disposed) != 0) return;
        var span = new ReadOnlySpan<byte>(e.Buffer, 0, e.BytesRecorded);

        var bus = _to48k!.Convert(span);
        if (bus.Length > 0) Bus48k?.Invoke(bus);

        var pcm16 = _to16k!.Convert(span);
        if (pcm16.Length == 0) return;
        foreach (var frame in _chunker!.Push(pcm16))
        {
            Level?.Invoke(Levels.RmsDbfs(frame));
            Frame16k?.Invoke(frame); // nouveau tableau par trame : le consommateur peut le conserver
        }
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is null || Volatile.Read(ref _disposed) != 0) return;
        var capture = sender as WasapiCapture;
        lock (_gate)
        {
            // Permet un Start() ultérieur : l'instance perdue est abandonnée.
            if (capture is not null && ReferenceEquals(_capture, capture)) _capture = null;
        }
        var message = $"Le micro n'est plus disponible : {e.Exception.Message}";
        Task.Run(() =>
        {
            if (capture is not null)
            {
                capture.DataAvailable -= OnData;
                capture.RecordingStopped -= OnStopped;
                try { capture.Dispose(); } catch { }
            }
            if (Volatile.Read(ref _disposed) == 0) Lost?.Invoke(message);
        }).Forget(WindowsDiagnostics.Failed("Micro : signalement de perte"));
    }

    public void Stop()
    {
        WasapiCapture? capture;
        lock (_gate)
        {
            capture = _capture;
            _capture = null;
        }
        if (capture is null) return;
        capture.DataAvailable -= OnData;
        capture.RecordingStopped -= OnStopped;
        try { capture.StopRecording(); } catch { }
        capture.Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Stop();
        if (_ownsDevice)
        {
            try { _device.Dispose(); } catch { }
        }
    }
}
