using Polyglotte.Core.Modes;

namespace Polyglotte.Core.Ui;

/// <summary>Sous-texte d'un segment du contrôle de mode.</summary>
public enum SegmentHint
{
    /// <summary>Texte habituel du segment (paire de langues, raccourci).</summary>
    Default,
    /// <summary>Mode demandé, mais pas celui qui s'applique (repli automatique).</summary>
    Requested,
    /// <summary>Mode qui s'applique à la place du mode demandé.</summary>
    Active,
    /// <summary>Muet : personne n'entend l'utilisateur.</summary>
    Silenced,
}

public readonly record struct SegmentState(bool On, SegmentHint Hint);

/// <summary>
/// État affiché des trois segments du mode : le segment allumé est le mode <b>effectif</b> (ce qui part vraiment vers
/// Discord) ; en repli, le mode demandé est marqué « demandé » et le mode effectif « actif ».
/// </summary>
public static class ModeSegments
{
    public static bool IsFallback(VoiceMode requested, VoiceMode effective) => requested != effective;

    public static IReadOnlyDictionary<VoiceMode, SegmentState> Describe(VoiceMode requested, VoiceMode effective)
    {
        var fallback = IsFallback(requested, effective);
        var result = new Dictionary<VoiceMode, SegmentState>();
        foreach (var mode in Enum.GetValues<VoiceMode>())
        {
            var hint = SegmentHint.Default;
            if (fallback && mode == requested) hint = SegmentHint.Requested;
            else if (fallback && mode == effective) hint = SegmentHint.Active;
            else if (!fallback && mode == VoiceMode.Mute && effective == VoiceMode.Mute) hint = SegmentHint.Silenced;
            result[mode] = new SegmentState(mode == effective, hint);
        }
        return result;
    }
}
