namespace Polyglotte.Core.Setup;

public enum KeyReplacementDecision
{
    /// <summary>Aucune clé saisie.</summary>
    Empty,

    /// <summary>Clé jamais testée : la tester d'abord.</summary>
    Test,

    /// <summary>Test en cours : attendre son résultat.</summary>
    Wait,

    /// <summary>Gemini a refusé la clé : elle ne remplace jamais la clé enregistrée.</summary>
    Refused,

    /// <summary>Gemini injoignable (réseau) : remplacement seulement après une confirmation explicite.</summary>
    ConfirmUnreachable,

    /// <summary>La clé peut remplacer la clé enregistrée.</summary>
    Accept,
}

/// <summary>
/// Règle du changement de clé : une nouvelle clé ne remplace la clé enregistrée (qui fonctionne) qu'après un test
/// réussi ; si Gemini est injoignable, seulement après confirmation ; une clé refusée, jamais.
/// </summary>
public static class KeyReplacement
{
    public static KeyReplacementDecision Decide(bool hasKey, bool testing, KeyTestResult? result, bool unreachableConfirmed)
    {
        if (!hasKey) return KeyReplacementDecision.Empty;
        if (testing) return KeyReplacementDecision.Wait;
        return result switch
        {
            KeyTestResult.Ok => KeyReplacementDecision.Accept,
            KeyTestResult.Refused => KeyReplacementDecision.Refused,
            KeyTestResult.Unreachable => unreachableConfirmed ? KeyReplacementDecision.Accept : KeyReplacementDecision.ConfirmUnreachable,
            _ => KeyReplacementDecision.Test,
        };
    }
}
