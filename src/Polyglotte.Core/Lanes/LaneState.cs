namespace Polyglotte.Core.Lanes;

/// <summary>Sens de traduction d'une voie.</summary>
public enum LaneId
{
    /// <summary>Micro → Gemini → Discord (vers l'anglais par défaut).</summary>
    Outbound,

    /// <summary>Discord → Gemini → casque (vers le français).</summary>
    Inbound,
}

/// <summary>État d'une <see cref="TranslationLane"/>.</summary>
public enum LaneState
{
    /// <summary>Désactivée.</summary>
    Off,

    /// <summary>Activée, sans session, en bonne santé : la session s'ouvre à la première parole.</summary>
    Idle,

    /// <summary>Première connexion en cours (saine tant que le délai de connexion n'est pas dépassé).</summary>
    Connecting,

    /// <summary>Session ouverte : l'audio part vers Gemini.</summary>
    Live,

    /// <summary>Session perdue ou connexion échouée : nouvelles tentatives selon le backoff (mauvaise santé).</summary>
    Reconnecting,

    /// <summary>Erreur non récupérable, par exemple une clé refusée (401/403) : plus de tentative avant réactivation.</summary>
    Failed,
}
