namespace Polyglotte.Platform;

/// <summary>
/// La bibliothèque native du système (macOS : libPolyglotteAudioMac.dylib) est absente ou d'une autre version :
/// l'appli ne peut pas démarrer.
/// </summary>
public sealed class PlatformLibraryException(string message, Exception? inner = null) : Exception(message, inner);
