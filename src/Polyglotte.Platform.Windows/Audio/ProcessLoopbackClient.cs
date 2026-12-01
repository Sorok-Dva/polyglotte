using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>
/// Capture « process loopback » (audio d'un processus et de ses enfants) : NAudio 2.2.1 ne sait pas
/// l'activer, on appelle donc ActivateAudioInterfaceAsync("VAD\Process_Loopback") nous-mêmes puis on
/// enveloppe l'IAudioClient obtenu. Format demandé : 48 kHz / float 32 bits / stéréo (conversion automatique) : la
/// compensation du volume de Discord (voir <see cref="DiscordSessionVolume"/>) se fait avant toute réduction à 16 bits.
/// </summary>
internal sealed class ProcessLoopbackClient : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    private readonly Action<byte[]> _onData;
    private AudioClient? _client;
    private Thread? _thread;
    private volatile bool _run;
    private int _disposed;

    public ProcessLoopbackClient(Action<byte[]> onData) => _onData = onData;

    /// <summary>Levé (une fois) si le thread de capture s'arrête sur une erreur.</summary>
    public volatile bool Faulted;
    public string? FaultReason;

    public void Start(int pid)
    {
        // PROPVARIANT(VT_BLOB) -> AUDIOCLIENT_ACTIVATION_PARAMS { Type=1 (PROCESS_LOOPBACK), { pid, Mode=0 INCLUDE_TARGET_PROCESS_TREE } }
        var blob = Marshal.AllocHGlobal(12);
        var pv = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.WriteInt32(blob, 0, 1);
            Marshal.WriteInt32(blob, 4, pid);
            Marshal.WriteInt32(blob, 8, 0);
            for (var i = 0; i < 24; i++) Marshal.WriteByte(pv, i, 0);
            Marshal.WriteInt16(pv, 0, 65);        // VT_BLOB
            Marshal.WriteInt32(pv, 8, 12);        // cbSize
            Marshal.WriteIntPtr(pv, 16, blob);    // pBlobData

            var handler = new ActivateHandler();
            ActivateAudioInterfaceAsync("VAD\\Process_Loopback", new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), pv, handler, out _);
            if (!handler.Tcs.Task.Wait(8000)) throw new TimeoutException("L'activation de la capture Discord n'a pas répondu.");
            var (hr, obj) = handler.Tcs.Task.Result;
            if (hr != 0) throw new InvalidOperationException($"Activation de la capture Discord refusée (HRESULT 0x{hr:X8}).");

            var client = new AudioClient((IAudioClient)obj);
            try
            {
                var wf = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
                client.Initialize(AudioClientShareMode.Shared,
                    AudioClientStreamFlags.Loopback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                    2_000_000, 0, wf, Guid.Empty);
                var capture = client.AudioCaptureClient;
                client.Start();
                _client = client;
                _run = true;
                _thread = new Thread(() => Loop(capture, wf.BlockAlign)) { IsBackground = true, Name = "DiscordLoopback" };
                _thread.Start();
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(pv);
            Marshal.FreeHGlobal(blob);
        }
    }

    private void Loop(AudioCaptureClient capture, int blockAlign)
    {
        try
        {
            while (_run)
            {
                var next = capture.GetNextPacketSize();
                if (next == 0) { Thread.Sleep(10); continue; }
                while (next > 0 && _run)
                {
                    var p = capture.GetBuffer(out var frames, out var flags);
                    var bytes = frames * blockAlign;
                    var buf = new byte[bytes];
                    if ((flags & AudioClientBufferFlags.Silent) == 0 && bytes > 0) Marshal.Copy(p, buf, 0, bytes);
                    capture.ReleaseBuffer(frames);
                    if (bytes > 0) _onData(buf);
                    next = capture.GetNextPacketSize();
                }
            }
        }
        catch (Exception e)
        {
            FaultReason = e.Message;
            Faulted = true;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _run = false;
        if (_thread is not null && _thread != Thread.CurrentThread) _thread.Join(1000);
        try { _client?.Stop(); } catch { }
        try { _client?.Dispose(); } catch { }
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        IntPtr activationParams,
        IActivateCompletionHandler handler,
        out IActivateAsyncOp op);

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateCompletionHandler { [PreserveSig] int ActivateCompleted(IActivateAsyncOp op); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAsyncOp { [PreserveSig] int GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object iface); }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class ActivateHandler : IActivateCompletionHandler, IAgileObject
    {
        public readonly TaskCompletionSource<(int hr, object iface)> Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ActivateCompleted(IActivateAsyncOp op)
        {
            try { op.GetActivateResult(out var hr, out var o); Tcs.TrySetResult((hr, o)); }
            catch (Exception e) { Tcs.TrySetException(e); }
            return 0;
        }
    }
}
