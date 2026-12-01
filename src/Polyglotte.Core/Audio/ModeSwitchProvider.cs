using NAudio.Wave;
using Polyglotte.Core.Modes;

namespace Polyglotte.Core.Audio;

/// <summary>
/// Aiguille la sortie selon le mode : Translate lit uniquement <c>translated</c>, Direct lit
/// uniquement <c>direct</c>, Mute renvoie du silence. En Translate la voix brute n'est jamais lue.
/// Tout changement de mode vide les deux tampons (pas d'audio périmé rejoué plus tard) et est
/// atomique vis-à-vis de Read.
/// </summary>
public sealed class ModeSwitchProvider : IWaveProvider
{
    private readonly object _lock = new();
    private readonly LatencyCappedWaveProvider _translated;
    private readonly LatencyCappedWaveProvider _direct;
    private VoiceMode _mode = VoiceMode.Mute;

    public ModeSwitchProvider(LatencyCappedWaveProvider translated, LatencyCappedWaveProvider direct)
    {
        ArgumentNullException.ThrowIfNull(translated);
        ArgumentNullException.ThrowIfNull(direct);
        if (!translated.WaveFormat.Equals(direct.WaveFormat))
            throw new ArgumentException("Les deux sources doivent avoir le même format.", nameof(direct));
        _translated = translated;
        _direct = direct;
    }

    public WaveFormat WaveFormat => _translated.WaveFormat;

    public VoiceMode Mode
    {
        get { lock (_lock) return _mode; }
        set
        {
            lock (_lock)
            {
                if (_mode == value) return;
                _translated.Clear();
                _direct.Clear();
                _mode = value;
            }
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        lock (_lock)
        {
            switch (_mode)
            {
                case VoiceMode.Translate: return _translated.Read(buffer, offset, count);
                case VoiceMode.Direct: return _direct.Read(buffer, offset, count);
                default:
                    Array.Clear(buffer, offset, count);
                    return count;
            }
        }
    }
}
