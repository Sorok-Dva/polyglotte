namespace Polyglotte.Core.Modes;

/// <summary>Son d'un changement de mode manuel (raccourci, bouton, ou changement fait pendant une reconstruction).</summary>
public static class ModeCues
{
    /// <summary>Son du passage de <paramref name="from"/> à <paramref name="to"/> ; null si le mode ne change pas.</summary>
    public static Cue? For(VoiceMode from, VoiceMode to)
    {
        if (from == to) return null;
        return to switch
        {
            VoiceMode.Mute => Cue.Muted,
            VoiceMode.Direct => Cue.ManualDirect,
            _ => from == VoiceMode.Mute ? Cue.Unmuted : Cue.ManualTranslate,
        };
    }
}
