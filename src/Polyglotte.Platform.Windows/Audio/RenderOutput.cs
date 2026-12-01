using Polyglotte.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Polyglotte.Platform;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>Sortie de rendu WASAPI (partagé, 50 ms) sur un périphérique explicite ; source PCM 16 bits.</summary>
public sealed class RenderOutput : IRenderOutput
{
    private readonly MMDevice? _ownedDevice;
    private readonly WasapiOut _out;
    private readonly VolumeWaveProvider16 _volume;
    private int _disposed;

    /// <param name="ownsDevice">
    /// Vrai : le périphérique est libéré avec la sortie (après son arrêt). Si le constructeur lève, il reste à l'appelant.
    /// </param>
    public RenderOutput(MMDevice device, IWaveProvider source, float volume, bool ownsDevice = false)
    {
        _ownedDevice = ownsDevice ? device : null;
        _volume = new VolumeWaveProvider16(source) { Volume = volume };
        _out = new WasapiOut(device, AudioClientShareMode.Shared, true, 50);
        try
        {
            _out.Init(_volume);
        }
        catch
        {
            _out.Dispose();
            throw;
        }
        _out.PlaybackStopped += OnStopped;
    }

    /// <summary>Levé sur un thread du pool (jamais sur le thread de lecture NAudio) : un gestionnaire peut appeler Dispose.</summary>
    public event Action<string>? Lost;

    public float Volume
    {
        get => _volume.Volume;
        set => _volume.Volume = value;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _out.Play();
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is null || Volatile.Read(ref _disposed) != 0) return;
        var message = $"La sortie audio n'est plus disponible : {e.Exception.Message}";
        Task.Run(() => { if (Volatile.Read(ref _disposed) == 0) Lost?.Invoke(message); }).Forget(WindowsDiagnostics.Failed("Sortie audio : signalement de perte"));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _out.PlaybackStopped -= OnStopped;
        try { _out.Stop(); } catch { }
        try { _out.Dispose(); }
        finally
        {
            try { _ownedDevice?.Dispose(); } catch { }
        }
    }
}
