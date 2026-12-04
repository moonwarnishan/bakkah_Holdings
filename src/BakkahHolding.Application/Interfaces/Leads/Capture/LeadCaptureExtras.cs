namespace BakkahHolding.Application.Interfaces;

// LM1 additions (new file so the foundation-owned contract files stay untouched).

/// <summary>A lead that was manually merged into another one. CanUnmerge is false when its record is not restorable.</summary>
public sealed record LeadMergedItem(int LeadId, string ReferenceNo, string Name, DateTime? MergedAt, bool IsAnonymized);

/// <summary>Where a merged-away lead went (shown on the secondary lead page).</summary>
public sealed record LeadMergedIntoInfo(int PrimaryLeadId, string PrimaryReferenceNo, bool PrimaryVisible);

/// <summary>Read side of manual merges for the lead detail panels. Every method applies the viewer scope.</summary>
public interface ILeadMergeQueries
{
    /// <summary>Leads merged into <paramref name="primaryLeadId"/> (only those the viewer may see).</summary>
    Task<IReadOnlyList<LeadMergedItem>> GetMergedIntoAsync(int primaryLeadId, LeadScope scope, CancellationToken ct = default);

    /// <summary>When <paramref name="leadId"/> itself was merged away, the primary lead it went into; otherwise null.</summary>
    Task<LeadMergedIntoInfo?> GetMergedIntoPrimaryAsync(int leadId, LeadScope scope, CancellationToken ct = default);
}

/// <summary>Maps legacy Consult / Contact ids to the lead that now holds them (used by the old admin screens to redirect).</summary>
public interface ILeadLegacyLookup
{
    Task<int?> FindLeadIdByConsultAsync(int consultId, CancellationToken ct = default);
    Task<int?> FindLeadIdByContactAsync(int contactId, CancellationToken ct = default);
}
