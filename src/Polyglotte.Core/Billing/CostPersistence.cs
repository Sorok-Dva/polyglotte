namespace Polyglotte.Core.Billing;

/// <summary>
/// Part du coût de session pas encore ajoutée au cumul persisté. Chaque persistance (périodique ou à la
/// fermeture) n'ajoute que le delta depuis la précédente : la somme des deltas vaut le coût de session final.
/// Le delta peut être négatif quand l'estimation est corrigée à la baisse (passage des durées aux tokens).
/// </summary>
public sealed class CostPersistence
{
    private readonly object _gate = new();
    private decimal _persisted;

    /// <summary>Delta à ajouter au cumul ; le considère désormais comme persisté.</summary>
    public decimal TakeDelta(decimal sessionCost)
    {
        lock (_gate)
        {
            var delta = sessionCost - _persisted;
            _persisted = sessionCost;
            return delta;
        }
    }

    /// <summary>Delta pas encore persisté (pour l'affichage du total), sans le consommer.</summary>
    public decimal Pending(decimal sessionCost)
    {
        lock (_gate) return sessionCost - _persisted;
    }
}
