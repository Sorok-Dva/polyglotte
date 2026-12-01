namespace Polyglotte.Platform;

/// <summary>Garde la clé API, jamais en clair sur disque (Windows : DPAPI ; Mac : Trousseau).</summary>
public interface ISecretStore
{
    /// <summary>Enregistre la clé ; faux si l'enregistrement a échoué (jamais supposé réussi).</summary>
    bool Save(string key);

    /// <summary>Clé en clair, ou null si absente ou illisible (autre compte, fichier modifié).</summary>
    string? Load();

    /// <summary>Oublie la clé ; faux si l'enregistrement a échoué.</summary>
    bool Delete();
}
