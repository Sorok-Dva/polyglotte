using System.Diagnostics;
using System.Runtime.InteropServices;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Platform;
using Polyglotte.Platform;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>
/// Capture de l'audio de Discord : cherche la racine toutes les 3 s tant qu'elle n'est pas attachée,
/// s'attache via la capture « process loopback », se détache quand le processus se termine.
/// Aucune trame n'est produite tant que Discord est silencieux. Avec un <see cref="OriginalVoicesHost"/>, règle aussi
/// le volume de Discord dans le mélangeur de Windows (<see cref="DiscordSessionVolume"/>) et compense la capture en
/// conséquence : la traduction reçoit la voix au niveau d'origine. Discord est restauré à la libération.
/// </summary>
public sealed class DiscordCapture : IAppAudioCapture
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    private readonly Func<IReadOnlyList<ProcInfo>> _lister;
    private readonly DiscordSessionVolume? _volume;
    // Thread de capture seulement : repli de la compensation si elle sature (capture qui ne suivrait pas le volume).
    private readonly CompensationClipGuard _clipGuard = new(
        ProcessLoopbackClient.SampleRate * ProcessLoopbackClient.Channels, WindowsDiagnostics.Warn);
    // Jamais libéré : le worker peut encore l'attendre pendant Dispose.
    private readonly ManualResetEventSlim _stop = new(false);
    private Thread? _worker;
    private readonly object _gate = new();
    private int _disposed;
    private volatile bool _attached;

    private ProcessLoopbackClient? _client;
    private Process? _process;
    private PcmConverter? _converter;
    private FrameChunker? _chunker;

    public DiscordCapture(Func<IReadOnlyList<ProcInfo>> lister, OriginalVoicesHost? originalVoices = null)
    {
        _lister = lister;
        if (originalVoices is not null)
            _volume = new DiscordSessionVolume(lister, originalVoices.ReadRestore(), originalVoices.WriteRestore);
    }

    /// <summary>Baisse (ou restaure, à 1) Discord dans le mélangeur de Windows. Non bloquant, tout thread.</summary>
    public void SetOriginalVolume(float volume)
    {
        if (Volatile.Read(ref _disposed) == 0) _volume?.SetVolume(volume);
    }

    /// <summary>Levé sur le thread de capture. Aucun événement n'est levé une fois Dispose commencé.</summary>
    public event Action<byte[]>? Frame16k;
    /// <summary>Levé sur le thread de capture (mêmes conditions que Frame16k).</summary>
    public event Action<double>? Level;
    /// <summary>Levé sur le thread de surveillance de la capture (ne pas y appeler Dispose de façon bloquante).</summary>
    public event Action<bool>? AttachedChanged;

    /// <summary>Démarre la recherche de Discord. À appeler après l'abonnement aux événements.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        lock (_gate)
        {
            if (_worker is not null) return;
            _worker = new Thread(Run) { IsBackground = true, Name = "DiscordCapture" };
            _worker.Start();
        }
    }

    public bool Attached => _attached;

    /// <summary>Dernière erreur d'attache (pour l'autotest et les journaux), ou null.</summary>
    public string? LastError { get; private set; }

    private void Run()
    {
        while (!_stop.IsSet)
        {
            try
            {
                if (!_attached) TryAttach();
                else if (IsLost()) Detach();
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Detach();
            }
            // Attaché : on surveille la fin du processus plus souvent ; sinon, toutes les 3 s.
            if (_stop.IsSet) break;
            _stop.Wait(_attached ? TimeSpan.FromMilliseconds(500) : PollInterval);
        }
        Detach();
    }

    private bool IsLost()
    {
        var client = _client;
        if (client is null || client.Faulted)
        {
            LastError = client?.FaultReason;
            return true;
        }
        try { return _process is null || _process.HasExited; }
        catch { return true; }
    }

    private void TryAttach()
    {
        var root = DiscordProcessLocator.FindRoot(_lister());
        if (root is null) return;

        Process process;
        try { process = Process.GetProcessById(root.Value); }
        catch (ArgumentException) { return; } // disparu entre-temps
        try { _ = process.Handle; } // épingle le processus : évite la réutilisation du PID
        catch { process.Dispose(); return; }

        var converter = new PcmConverter(
            new PcmFormat(ProcessLoopbackClient.SampleRate, ProcessLoopbackClient.Channels, PcmEncoding.Float32),
            AudioConstants.InputSampleRate);
        var chunker = new FrameChunker(AudioConstants.InputFrameBytes);
        var client = new ProcessLoopbackClient(raw => OnRaw(raw, converter, chunker));
        try
        {
            client.Start(root.Value);
        }
        catch (Exception e)
        {
            client.Dispose();
            process.Dispose();
            LastError = e.Message;
            return;
        }

        lock (_gate)
        {
            if (_stop.IsSet)
            {
                // Dispose a commencé pendant l'activation : on ne publie rien.
                client.Dispose();
                process.Dispose();
                return;
            }
            _client = client;
            _process = process;
            _converter = converter;
            _chunker = chunker;
            _attached = true;
        }
        LastError = null;
        RaiseAttached(true);
    }

    private void RaiseAttached(bool value)
    {
        if (!_stop.IsSet) AttachedChanged?.Invoke(value);
    }

    private void OnRaw(byte[] raw, PcmConverter converter, FrameChunker chunker)
    {
        if (_stop.IsSet) return;
        // Discord baissé dans le mélangeur : la capture le reçoit baissé, on lui rend son niveau (float, écrêté à ±1,
        // gain réduit par le garde-fou s'il sature).
        if (_volume is { CaptureGain: var gain } && gain != 1f)
            _clipGuard.Process(MemoryMarshal.Cast<byte, float>(raw.AsSpan(0, raw.Length / 4 * 4)), gain);
        var pcm16 = converter.Convert(raw);
        if (pcm16.Length == 0) return;
        foreach (var frame in chunker.Push(pcm16))
        {
            if (_stop.IsSet) return;
            Level?.Invoke(Levels.RmsDbfs(frame));
            Frame16k?.Invoke(frame);
        }
    }

    private void Detach()
    {
        ProcessLoopbackClient? client;
        Process? process;
        bool wasAttached;
        lock (_gate)
        {
            client = _client; process = _process;
            _client = null; _process = null; _converter = null; _chunker = null;
            wasAttached = _attached;
            _attached = false;
        }
        client?.Dispose();
        process?.Dispose();
        if (wasAttached) RaiseAttached(false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Set();
        Thread? worker;
        lock (_gate) worker = _worker;
        // Depuis le worker lui-même (gestionnaire d'événement) on ne peut pas s'attendre : il se terminera seul.
        if (worker is not null && worker != Thread.CurrentThread) worker.Join(3000);
        Detach(); // si l'activation est encore en cours, TryAttach libérera son client (voir _stop)
        _volume?.Dispose(); // restaure Discord dans le mélangeur
    }
}
