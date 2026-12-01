using NAudio.Dsp;

namespace Polyglotte.Core.Audio;

/// <summary>
/// Convertit un flux PCM (Int16/Float32, n canaux) en Int16 LE mono à la fréquence demandée.
/// L'état du rééchantillonneur est conservé entre deux appels (conversion en flux).
/// </summary>
public sealed class PcmConverter
{
    private readonly PcmFormat _input;
    private readonly int _outputSampleRate;
    private readonly WdlResampler? _resampler;
    private long _totalIn;
    private long _totalOut;
    private byte[] _partial = []; // octets d'une trame incomplète reçue en fin d'appel

    public PcmConverter(PcmFormat input, int outputSampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(input.Channels, 1);
        _input = input;
        _outputSampleRate = outputSampleRate;
        if (input.SampleRate != outputSampleRate)
        {
            _resampler = new WdlResampler();
            _resampler.SetMode(true, 2, false);
            _resampler.SetFilterParms();
            _resampler.SetFeedMode(true);
            _resampler.SetRates(input.SampleRate, outputSampleRate);
        }
    }

    public byte[] Convert(ReadOnlySpan<byte> input)
    {
        var bytesPerSample = _input.Encoding == PcmEncoding.Float32 ? 4 : 2;
        var frameBytes = bytesPerSample * _input.Channels;

        ReadOnlySpan<byte> data = input;
        if (_partial.Length > 0)
        {
            var joined = new byte[_partial.Length + input.Length];
            _partial.CopyTo(joined, 0);
            input.CopyTo(joined.AsSpan(_partial.Length));
            data = joined;
        }
        var frames = data.Length / frameBytes;
        _partial = data[(frames * frameBytes)..].ToArray();
        if (frames == 0) return [];

        var mono = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            float sum = 0;
            for (var c = 0; c < _input.Channels; c++)
            {
                var off = (i * _input.Channels + c) * bytesPerSample;
                sum += _input.Encoding == PcmEncoding.Float32
                    ? BitConverter.ToSingle(data.Slice(off, 4))
                    : BitConverter.ToInt16(data.Slice(off, 2)) / 32768f;
            }
            mono[i] = sum / _input.Channels;
        }

        float[] samples;
        if (_resampler is null)
        {
            samples = mono;
        }
        else
        {
            var wanted = _resampler.ResamplePrepare(frames, 1, out var inBuf, out var inOff);
            Array.Copy(mono, 0, inBuf, inOff, Math.Min(wanted, frames));
            // En mode "feed", le rééchantillonneur produit tout ce qu'on lui laisse de place :
            // on borne la sortie au nombre d'échantillons attendu pour l'entrée cumulée.
            _totalIn += frames;
            var maxOut = (int)Math.Max(0, _totalIn * _outputSampleRate / _input.SampleRate - _totalOut);
            var outBuf = new float[maxOut];
            var produced = _resampler.ResampleOut(outBuf, 0, wanted, maxOut, 1);
            _totalOut += produced;
            samples = outBuf.AsSpan(0, produced).ToArray();
        }

        var result = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var v = Math.Clamp(samples[i] * 32768f, short.MinValue, short.MaxValue);
            BitConverter.TryWriteBytes(result.AsSpan(i * 2), (short)v);
        }
        return result;
    }
}
