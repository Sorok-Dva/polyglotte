using System.Buffers;
using System.Collections.Concurrent;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// Sort l'audio capturé du thread temps réel de Core Audio : le rappel natif copie les échantillons dans un tableau
/// du pool et les met en file (ni verrou, ni attente) ; un thread dédié les convertit et lève les événements. La file
/// est bornée (au-delà, les blocs sont perdus et comptés) pour ne jamais grossir si le consommateur prend du retard.
/// </summary>
internal sealed class CaptureQueue : IDisposable
{
    private const int MaxPending = 400; // ≈ 4 s de blocs de 10 ms
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(10);

    private readonly record struct Block(float[] Samples, int Count, int Channels, double SampleRate);

    private readonly ConcurrentQueue<Block> _queue = new();
    private readonly Action<ReadOnlyMemory<float>, int, double> _consumer;
    private readonly Thread _thread;
    private volatile bool _stopping;
    private int _pending;
    private long _dropped;

    /// <param name="consumer">(échantillons entrelacés, canaux, fréquence) sur le thread de la file ; ne doit pas lever.</param>
    public CaptureQueue(string name, Action<ReadOnlyMemory<float>, int, double> consumer)
    {
        _consumer = consumer;
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.Start();
    }

    /// <summary>Blocs perdus parce que la file était pleine.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>Thread temps réel : copie et met en file. Ne bloque jamais.</summary>
    public unsafe void Push(float* samples, int frames, int channels, double sampleRate)
    {
        if (_stopping || samples is null || frames <= 0 || channels <= 0 || !(sampleRate > 0)) return;
        if (Volatile.Read(ref _pending) >= MaxPending)
        {
            Interlocked.Increment(ref _dropped);
            return;
        }
        var count = frames * channels;
        var buffer = ArrayPool<float>.Shared.Rent(count);
        new ReadOnlySpan<float>(samples, count).CopyTo(buffer);
        _queue.Enqueue(new Block(buffer, count, channels, sampleRate));
        Interlocked.Increment(ref _pending);
    }

    private void Run()
    {
        while (true)
        {
            var stopping = _stopping;
            while (_queue.TryDequeue(out var block))
            {
                Interlocked.Decrement(ref _pending);
                try
                {
                    if (!_stopping) _consumer(block.Samples.AsMemory(0, block.Count), block.Channels, block.SampleRate);
                }
                catch (Exception e)
                {
                    MacDiagnostics.Warn($"{_thread.Name} : {e.Message}");
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(block.Samples);
                }
            }
            if (stopping) return;
            Thread.Sleep(Poll);
        }
    }

    /// <summary>
    /// Arrête le thread (après la fermeture native : plus aucun <see cref="Push"/>). Ne lève plus d'événement ensuite.
    /// Depuis le thread de la file lui-même (gestionnaire d'événement), n'attend pas.
    /// </summary>
    public void Dispose()
    {
        _stopping = true;
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(2));
    }
}
