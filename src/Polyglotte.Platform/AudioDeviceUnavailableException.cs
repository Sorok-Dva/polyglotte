namespace Polyglotte.Platform;

/// <summary>Le périphérique demandé n'existe pas ou n'est plus actif (débranché, désactivé).</summary>
public sealed class AudioDeviceUnavailableException(string message) : Exception(message);
