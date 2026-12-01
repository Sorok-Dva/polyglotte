namespace Polyglotte.Core.Gemini;

public sealed class GeminiConnectException(string message, bool isAuthError, Exception? inner = null)
    : Exception(message, inner)
{
    public bool IsAuthError { get; } = isAuthError;
}
