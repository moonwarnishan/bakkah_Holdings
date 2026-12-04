namespace BakkahHolding.Application.Interfaces;

/// <summary>Tells whether a property's status is currently driven by a booking or lease (and so must not be edited by hand).</summary>
public interface IPropertyStatusGuard
{
    Task<bool> IsStatusDrivenAsync(int propertyId, CancellationToken ct = default);

    /// <summary>
    /// True when money or obligations hang on the property: a live booking, an unfinished installment plan, or a
    /// draft/active lease. Such a property must never be deleted (its records would vanish while jobs keep running).
    /// </summary>
    Task<bool> HasFinancialRecordsAsync(int propertyId, CancellationToken ct = default);
}
