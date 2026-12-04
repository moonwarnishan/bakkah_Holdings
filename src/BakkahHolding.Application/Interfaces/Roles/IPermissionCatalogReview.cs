namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// Tracks permissions added to the catalog after a custom role was last reviewed (gap G4). System roles get new
/// defaults automatically at start-up; custom roles are never touched, so admins review them here.
/// </summary>
public interface IPermissionCatalogReview
{
    /// <summary>Role name to the new permission keys that custom role does not hold and has not reviewed yet.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetPendingByRoleAsync(CancellationToken ct = default);

    /// <summary>New, unreviewed permission keys for one custom role (empty when none or not a custom role).</summary>
    Task<IReadOnlyList<string>> GetPendingForRoleAsync(string roleName, CancellationToken ct = default);

    /// <summary>One-click review: marks every permission added so far as reviewed for the role.</summary>
    Task MarkReviewedAsync(string roleName, CancellationToken ct = default);
}
