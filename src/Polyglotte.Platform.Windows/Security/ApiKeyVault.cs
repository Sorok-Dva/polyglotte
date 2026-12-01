using System.Security.Cryptography;
using System.Text;

namespace Polyglotte.Platform.Windows.Security;

/// <summary>Chiffre la clé API avec DPAPI (utilisateur Windows courant, entropie « Polyglotte.v1 »).</summary>
public static class ApiKeyVault
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Polyglotte.v1");

    /// <summary>Clé chiffrée, en base64.</summary>
    public static string Protect(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(cipher);
    }

    /// <summary>Clé en clair, ou null si absente, illisible ou chiffrée par un autre utilisateur.</summary>
    public static string? Unprotect(string? b64)
    {
        if (string.IsNullOrWhiteSpace(b64)) return null;
        try
        {
            var plain = ProtectedData.Unprotect(Convert.FromBase64String(b64), Entropy, DataProtectionScope.CurrentUser);
            var key = Encoding.UTF8.GetString(plain);
            return key.Length == 0 ? null : key;
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
