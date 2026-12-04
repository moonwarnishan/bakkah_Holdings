using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// M6 Services
// =================================================================================================

public sealed record SubmitServiceRequest(
    int ServiceItemId, string UserId, string ContactName, string ContactPhone, string? ContactEmail,
    string? Address, int? PropertyId, DateTime? PreferredDate, string? Notes);

public sealed record ServiceRequestResult(bool Success, ServiceRequest? Request, string? Error)
{
    public static ServiceRequestResult Fail(string error) => new(false, null, error);
}

public sealed record ServiceRequestSearch(
    ServiceRequestStatus? Status = null, int? CategoryId = null, string? ProviderUserId = null, string? UserId = null,
    string? Query = null, int Page = 1, int PageSize = 20);

public interface IServiceCatalogService
{
    // Public
    Task<IReadOnlyList<ServiceCategory>> GetActiveCategoriesAsync(CancellationToken ct = default);
    Task<ServiceCategory?> GetCategoryBySlugAsync(string slug, CancellationToken ct = default);
    Task<ServiceItem?> GetItemBySlugAsync(string categorySlug, string itemSlug, CancellationToken ct = default);
    Task<IReadOnlyList<ServiceItem>> GetFeaturedItemsAsync(int take = 6, CancellationToken ct = default);

    // Admin
    Task<IReadOnlyList<ServiceCategory>> GetAllCategoriesAsync(CancellationToken ct = default);
    Task<ServiceCategory?> GetCategoryAsync(int id, CancellationToken ct = default);
    Task<ServiceCategory> SaveCategoryAsync(ServiceCategory category, CancellationToken ct = default);
    Task DeleteCategoryAsync(int id, string? deletedBy, CancellationToken ct = default);
    Task<PagedList<ServiceItem>> SearchItemsAsync(int? categoryId, string? query, int page = 1, int pageSize = 20, CancellationToken ct = default);
    Task<ServiceItem?> GetItemAsync(int id, CancellationToken ct = default);
    Task<ServiceItem> SaveItemAsync(ServiceItem item, CancellationToken ct = default);
    Task DeleteItemAsync(int id, string? deletedBy, CancellationToken ct = default);
}

public interface IServiceRequestService
{
    Task<ServiceRequestResult> SubmitAsync(SubmitServiceRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<ServiceRequest>> ListForUserAsync(string userId, CancellationToken ct = default);
    Task<ServiceRequest?> GetForUserAsync(int id, string userId, CancellationToken ct = default);
    Task<ServiceRequest?> GetAsync(int id, CancellationToken ct = default);
    Task<PagedList<ServiceRequest>> SearchAsync(ServiceRequestSearch search, CancellationToken ct = default);

    /// <summary>Admin quotes a price (status Quoted). Customer then confirms/pays.</summary>
    Task<ServiceRequestResult> QuoteAsync(int id, decimal amount, string adminUserId, CancellationToken ct = default);
    Task<ServiceRequestResult> ConfirmAsync(int id, string actorUserId, bool isAdmin, CancellationToken ct = default);
    Task<ServiceRequestResult> CancelAsync(int id, string actorUserId, bool isAdmin, string? reason, CancellationToken ct = default);
    Task<ServiceRequestResult> RejectAsync(int id, string adminUserId, string? reason, CancellationToken ct = default);

    /// <summary>Admin assigns to a user holding the ServiceProvider role (verified server-side).</summary>
    Task<ServiceRequestResult> AssignAsync(int id, string providerUserId, string adminUserId, CancellationToken ct = default);
    Task<IReadOnlyList<ServiceProviderOption>> GetProviderOptionsAsync(CancellationToken ct = default);

    // Provider
    Task<PagedList<ServiceRequest>> ListForProviderAsync(string providerUserId, ServiceRequestStatus? status, int page = 1, int pageSize = 20, CancellationToken ct = default);
    /// <summary>Provider may only move their own assigned request InProgress/Completed (ownership checked).</summary>
    Task<ServiceRequestResult> UpdateByProviderAsync(int id, string providerUserId, ServiceRequestStatus newStatus, string? notes, CancellationToken ct = default);

    /// <summary>Optional online payment for the quoted/base amount through IPaymentService.</summary>
    Task<PaymentSessionResult> StartPaymentAsync(int id, string userId, CancellationToken ct = default);
}

public sealed record ServiceProviderOption(string UserId, string DisplayName, string? Email, int OpenRequests);

// =================================================================================================
// M5 Team / Board
// =================================================================================================

public sealed record TeamGroupWithMembers(TeamGroup Group, IReadOnlyList<TeamMember> Members);

public interface ITeamService
{
    // Public
    Task<IReadOnlyList<TeamGroupWithMembers>> GetPublicTeamAsync(CancellationToken ct = default);
    Task<TeamMember?> GetPublicMemberBySlugAsync(string slug, CancellationToken ct = default);

    // Admin
    Task<IReadOnlyList<TeamGroup>> GetGroupsAsync(CancellationToken ct = default);
    Task<TeamGroup?> GetGroupAsync(int id, CancellationToken ct = default);
    Task<TeamGroup> SaveGroupAsync(TeamGroup group, CancellationToken ct = default);
    Task<bool> DeleteGroupAsync(int id, string? deletedBy, CancellationToken ct = default);
    Task<IReadOnlyList<TeamMember>> GetMembersAsync(int? groupId, CancellationToken ct = default);
    Task<TeamMember?> GetMemberAsync(int id, CancellationToken ct = default);
    Task<TeamMember> SaveMemberAsync(TeamMember member, CancellationToken ct = default);
    Task DeleteMemberAsync(int id, string? deletedBy, CancellationToken ct = default);
    Task ReorderMembersAsync(int groupId, IReadOnlyList<int> orderedMemberIds, CancellationToken ct = default);
}

// =================================================================================================
// Menus (M3 admin CRUD, M1 rendering)
// =================================================================================================

public sealed class MenuNode
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public string? Url { get; set; }
    public bool OpenInNewTab { get; set; }
    public List<MenuNode> Children { get; set; } = new();
}

public interface IMenuService
{
    /// <summary>
    /// Renderable tree for the current language, already filtered by IsActive, RequiresAuth and PermissionKey.
    /// Cached per language; invalidated on save.
    /// </summary>
    Task<IReadOnlyList<MenuNode>> GetMenuAsync(MenuLocation location, string? lang, bool isAuthenticated, Func<string, bool> hasPermission, CancellationToken ct = default);

    Task<IReadOnlyList<MenuItem>> GetAllAsync(MenuLocation location, CancellationToken ct = default);
    Task<MenuItem?> GetAsync(int id, CancellationToken ct = default);
    Task<MenuItem> SaveAsync(MenuItem item, CancellationToken ct = default);
    Task DeleteAsync(int id, string? deletedBy, CancellationToken ct = default);
    Task ReorderAsync(MenuLocation location, int? parentId, IReadOnlyList<int> orderedIds, CancellationToken ct = default);
    void Invalidate();
}
