namespace Polyglotte.Platform;

/// <summary>
/// Raccourcis clavier globaux (actifs même quand le jeu a le focus). À créer, utiliser et libérer sur le thread de
/// l'interface ; les actions y sont exécutées et ne doivent pas lever d'exception.
/// </summary>
public interface IGlobalHotkeys : IDisposable
{
    /// <summary>Enregistre un raccourci comme « Ctrl+Alt+M » ; faux s'il est invalide ou déjà pris par une autre application.</summary>
    bool Register(string gesture, Action action);

    /// <summary>Désenregistre et oublie tous les raccourcis (avant d'en enregistrer d'autres) ; met fin à une suspension.</summary>
    void Clear();

    /// <summary>Désactive les raccourcis sans les oublier (saisie d'un raccourci dans les paramètres).</summary>
    void Suspend();

    /// <summary>Réactive les raccourcis suspendus ; faux si l'un d'eux n'a pas pu être réenregistré.</summary>
    bool Resume();
}
