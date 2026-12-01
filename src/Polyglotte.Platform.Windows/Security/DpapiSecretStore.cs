using Polyglotte.Platform;

namespace Polyglotte.Platform.Windows.Security;

/// <summary>
/// Clé API chiffrée par DPAPI (<see cref="ApiKeyVault"/>) ; le résultat (base64) est rangé dans les paramètres par les
/// délégués fournis. La clé en clair n'est jamais écrite.
/// </summary>
public sealed class DpapiSecretStore(Func<string?> readBlob, Func<string?, bool> writeBlob) : ISecretStore
{
    public bool Save(string key) => writeBlob(ApiKeyVault.Protect(key));

    public string? Load() => ApiKeyVault.Unprotect(readBlob());

    public bool Delete() => writeBlob(null);
}
