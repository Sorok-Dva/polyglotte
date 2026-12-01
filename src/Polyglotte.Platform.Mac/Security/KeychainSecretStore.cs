using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Security;

/// <summary>
/// Clé API dans le Trousseau de session (mot de passe générique, service « com.sorokdva.polyglotte », compte
/// « gemini-api-key »). Le champ EncryptedApiKey des paramètres n'est pas utilisé sur macOS (il reste null) : la clé
/// n'est jamais écrite sur disque par l'appli. Après une mise à jour de l'appli (signature ad hoc), macOS peut
/// redemander une fois l'accès à l'élément.
/// </summary>
internal sealed class KeychainSecretStore : ISecretStore
{
    public const string Service = "com.sorokdva.polyglotte";
    public const string Account = "gemini-api-key";

    /// <summary>Dernier code du Trousseau (OSStatus) d'une opération en échec, pour les journaux.</summary>
    public int LastStatus { get; private set; }

    public bool Save(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        LastStatus = PaNative.KeychainSave(Service, Account, key);
        if (LastStatus != 0) MacDiagnostics.Warn($"Trousseau : enregistrement impossible (OSStatus {LastStatus}).");
        return LastStatus == 0;
    }

    public string? Load()
    {
        var value = PaNative.KeychainLoad(Service, Account, out var status);
        LastStatus = status;
        if (status != 0 && status != PaNative.KeychainItemNotFound)
            MacDiagnostics.Warn($"Trousseau : lecture impossible (OSStatus {status}).");
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public bool Delete()
    {
        LastStatus = PaNative.KeychainDelete(Service, Account);
        if (LastStatus != 0) MacDiagnostics.Warn($"Trousseau : suppression impossible (OSStatus {LastStatus}).");
        return LastStatus == 0;
    }
}
