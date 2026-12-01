using System.Diagnostics;
using Polyglotte.App.Logging;

namespace Polyglotte.App.Views;

/// <summary>Ouvre une adresse web avec le navigateur par défaut du système.</summary>
public static class Links
{
    public const string AiStudioApiKey = "https://aistudio.google.com/apikey";

    public static void Open(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Log.Warn("Ouverture de {Uri} impossible : {Message}", uri, e.Message); }
    }
}
