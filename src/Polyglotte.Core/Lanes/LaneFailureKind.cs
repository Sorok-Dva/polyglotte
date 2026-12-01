namespace Polyglotte.Core.Lanes;

/// <summary>Cause d'un état <see cref="LaneState.Failed"/> (l'interface n'affiche pas la même consigne).</summary>
public enum LaneFailureKind
{
    /// <summary>La voie n'est pas en échec.</summary>
    None,

    /// <summary>Gemini a refusé la clé API : il faut la changer.</summary>
    AuthRejected,

    /// <summary>Panne interne de la voie (boucle de commandes morte) : redémarrer l'appli.</summary>
    Internal,
}
