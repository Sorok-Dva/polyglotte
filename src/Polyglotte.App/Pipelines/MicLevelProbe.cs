using Polyglotte.App.Logging;
using Polyglotte.Platform;

namespace Polyglotte.App.Pipelines;

/// <summary>Vumètre de l'assistant : capture du micro choisi, niveau seulement (rien n'est envoyé ni lu).</summary>
internal sealed class MicLevelProbe : IDisposable
{
    private readonly IMicCapture _mic;

    private MicLevelProbe(IMicCapture mic) => _mic = mic;

    public LevelMeter Level { get; } = new();

    /// <summary>Ouvre le micro ; null s'il est introuvable ou inaccessible. Bloquant : hors de l'interface.</summary>
    public static MicLevelProbe? Open(IPlatformServices platform, string micId)
    {
        IMicCapture? mic = null;
        try
        {
            mic = platform.OpenMic(micId);
            var probe = new MicLevelProbe(mic);
            mic.Level += probe.Level.Set;
            mic.Start();
            return probe;
        }
        catch (AudioDeviceUnavailableException)
        {
            return null;
        }
        catch (Exception e)
        {
            Log.Warn("Assistant : micro inaccessible ({Message})", e.Message);
            mic?.Dispose();
            return null;
        }
    }

    /// <summary>Bloquant (arrêt de la capture) : hors de l'interface.</summary>
    public void Dispose() => _mic.Dispose();
}
