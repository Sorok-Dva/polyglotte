using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Polyglotte.Core;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Platform;
using Polyglotte.Platform;
using Cue = Polyglotte.Core.Modes.Cue;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>
/// Joue les sons d'état sur le casque. Refuse tout périphérique VB-Audio / CABLE (jamais sur CABLE Input).
/// Ne lève jamais d'exception ; le périphérique fourni appartient au lecteur, qui le libère après la lecture.
/// </summary>
public sealed class CuePlayer : ICuePlayer
{
    private sealed record Playback(WasapiOut Output, MMDevice Device)
    {
        private int _released;

        public void Release()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0) return;
            try { Output.Stop(); } catch { }
            try { Output.Dispose(); } catch { }
            try { Device.Dispose(); } catch { }
        }
    }

    private readonly Func<MMDevice> _headset;
    private readonly object _lock = new();
    private Playback? _current;
    private bool _disposed;

    /// <param name="headset">Ouvre le casque (l'appelant ne le libère pas) ; lève s'il est absent.</param>
    public CuePlayer(Func<MMDevice> headset) => _headset = headset;

    /// <summary>Erreur de la dernière lecture, ou null.</summary>
    public Exception? LastError { get; private set; }

    /// <summary>Vrai pour les périphériques du câble virtuel, interdits pour les sons.</summary>
    public static bool IsVirtualCable(string friendlyName) => DeviceResolver.IsVirtualCable(friendlyName);

    public void Play(Cue cue)
    {
        MMDevice? device = null;
        try
        {
            var samples = CueSynth.Render(cue, AudioConstants.BusSampleRate);
            var tail = AudioConstants.BusSampleRate / 10; // 100 ms de silence pour ne pas couper la fin
            var pcm = new byte[(samples.Length + tail) * 2];
            for (var i = 0; i < samples.Length; i++)
                BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(Math.Clamp(samples[i], -1f, 1f) * 32767f));

            device = _headset();
            if (IsVirtualCable(device.FriendlyName))
                throw new InvalidOperationException($"Les sons ne se jouent jamais sur le câble virtuel ({device.FriendlyName}).");

            var source = new RawSourceWaveStream(new MemoryStream(pcm), new WaveFormat(AudioConstants.BusSampleRate, 16, 1));
            var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 50);
            try { output.Init(source); }
            catch { output.Dispose(); throw; }

            var playback = new Playback(output, device);
            device = null; // désormais détenu par la lecture
            output.PlaybackStopped += (_, _) => Retire(playback);

            Playback? previous;
            lock (_lock)
            {
                if (_disposed) { Task.Run(playback.Release).Forget(WindowsDiagnostics.Failed("Sons : fermeture de la lecture")); return; }
                previous = _current;
                _current = playback;
            }
            if (previous is not null) Task.Run(previous.Release).Forget(WindowsDiagnostics.Failed("Sons : fermeture de la lecture"));
            output.Play();
            LastError = null;
        }
        catch (Exception e)
        {
            LastError = e;
            try { device?.Dispose(); } catch { }
        }
    }

    private void Retire(Playback playback)
    {
        lock (_lock)
        {
            if (ReferenceEquals(_current, playback)) _current = null;
        }
        // Libération hors du thread de rappel de WASAPI.
        Task.Run(playback.Release).Forget(WindowsDiagnostics.Failed("Sons : fermeture de la lecture"));
    }

    public void Dispose()
    {
        Playback? current;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            current = _current;
            _current = null;
        }
        current?.Release();
    }
}
