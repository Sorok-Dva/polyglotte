using Polyglotte.Core;
using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Platform;
using Cue = Polyglotte.Core.Modes.Cue;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// Joue les sons d'état sur le casque. Refuse tout câble virtuel (BlackHole, VB-Audio), tout agrégat ou sortie
/// multiple qui en contient un, et tout agrégat au contenu inconnu : jamais sur le câble.
/// Ne lève jamais d'exception. Un nouveau son coupe le précédent ; chaque sortie est fermée sur le pool à la fin du son.
/// </summary>
internal sealed class MacCuePlayer : ICuePlayer
{
    private const string HeadsetMissing = "Casque introuvable";
    private static readonly TimeSpan Tail = TimeSpan.FromMilliseconds(300);

    private readonly Func<string?> _headsetId;
    private readonly MacDeviceCatalog _catalog;
    private readonly object _lock = new();
    private MacRenderOutput? _current;
    private bool _disposed;

    /// <param name="headsetId">Identifiant du casque, relu à chaque son (null : casque absent).</param>
    public MacCuePlayer(Func<string?> headsetId, MacDeviceCatalog catalog)
    {
        _headsetId = headsetId;
        _catalog = catalog;
    }

    public Exception? LastError { get; private set; }

    public void Play(Cue cue)
    {
        MacRenderOutput? output = null;
        try
        {
            var samples = CueSynth.Render(cue, AudioConstants.BusSampleRate);
            var tail = AudioConstants.BusSampleRate / 10; // 100 ms de silence pour ne pas couper la fin
            var pcm = new byte[(samples.Length + tail) * 2];
            for (var i = 0; i < samples.Length; i++)
                BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(Math.Clamp(samples[i], -1f, 1f) * 32767f));

            var id = _headsetId() ?? throw new AudioDeviceUnavailableException(HeadsetMissing);
            var device = _catalog.Find(id, capture: false) ?? throw new AudioDeviceUnavailableException(HeadsetMissing);
            if (!DeviceResolver.IsSafeForSounds(device))
                throw new InvalidOperationException(
                    $"Les sons ne se jouent jamais sur le câble virtuel ni sur un agrégat qui le contient peut-être ({device.Name}).");

            var source = new RawSourceWaveStream(new MemoryStream(pcm), new WaveFormat(AudioConstants.BusSampleRate, 16, 1));
            output = new MacRenderOutput(id, source, 1f);
            output.Start();

            MacRenderOutput? previous;
            lock (_lock)
            {
                if (_disposed)
                {
                    Release(output);
                    return;
                }
                previous = _current;
                _current = output;
            }
            if (previous is not null) Release(previous);
            var playing = output;
            output = null; // désormais détenue par la lecture
            var duration = TimeSpan.FromSeconds((samples.Length + tail) / (double)AudioConstants.BusSampleRate) + Tail;
            Task.Delay(duration).ContinueWith(_ => Retire(playing), TaskScheduler.Default)
                .Forget(e => MacDiagnostics.Warn($"Sons : fermeture en échec : {e.Message}"));
            LastError = null;
        }
        catch (Exception e)
        {
            LastError = e;
            if (output is not null) Release(output);
        }
    }

    private void Retire(MacRenderOutput output)
    {
        lock (_lock)
        {
            if (ReferenceEquals(_current, output)) _current = null;
        }
        output.Dispose();
    }

    // Fermeture sur le pool : jamais depuis un rappel natif, et Play ne l'attend pas.
    private static void Release(MacRenderOutput output) =>
        Task.Run(output.Dispose).Forget(e => MacDiagnostics.Warn($"Sons : fermeture en échec : {e.Message}"));

    public void Dispose()
    {
        MacRenderOutput? current;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            current = _current;
            _current = null;
        }
        current?.Dispose();
    }
}
