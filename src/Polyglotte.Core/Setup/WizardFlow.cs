namespace Polyglotte.Core.Setup;

public enum WizardStep { ApiKey, Cable, Devices, Test, Discord }

/// <summary>Segment de la barre de progression de l'assistant.</summary>
public enum WizardStepMark { Done, Current, Todo }

/// <summary>
/// Navigation de l'assistant de premier lancement : on n'avance que si l'étape courante est satisfaite
/// (clé saisie et non refusée, CABLE présent, micro et casque choisis) ; le test est facultatif.
/// Les conditions sont tenues à jour par l'appelant.
/// </summary>
public sealed class WizardFlow
{
    public static int StepCount { get; } = Enum.GetValues<WizardStep>().Length;

    public WizardStep Step { get; private set; } = WizardStep.ApiKey;

    public bool HasKey { get; set; }
    public bool KeyRefused { get; set; }
    public bool CableFound { get; set; }
    public bool MicChosen { get; set; }
    public bool HeadsetChosen { get; set; }

    public int Index => (int)Step;
    public bool IsLast => Step == WizardStep.Discord;
    public bool CanGoBack => Step != WizardStep.ApiKey;
    public bool CanGoNext => !IsLast && IsSatisfied(Step);

    /// <summary>Dernière étape atteinte, et tout ce qui est indispensable est toujours là.</summary>
    public bool CanFinish => IsLast && IsSatisfied(WizardStep.ApiKey) && IsSatisfied(WizardStep.Cable) && IsSatisfied(WizardStep.Devices);

    /// <summary>Un segment par étape : faites, courante, à venir.</summary>
    public static IReadOnlyList<WizardStepMark> Progress(WizardStep current) =>
        Enum.GetValues<WizardStep>()
            .Select(s => s < current ? WizardStepMark.Done : s == current ? WizardStepMark.Current : WizardStepMark.Todo)
            .ToList();

    public bool GoNext()
    {
        if (!CanGoNext) return false;
        Step++;
        return true;
    }

    public bool GoBack()
    {
        if (!CanGoBack) return false;
        Step--;
        return true;
    }

    private bool IsSatisfied(WizardStep step) => step switch
    {
        WizardStep.ApiKey => HasKey && !KeyRefused,
        WizardStep.Cable => CableFound,
        WizardStep.Devices => MicChosen && HeadsetChosen,
        _ => true,
    };
}
