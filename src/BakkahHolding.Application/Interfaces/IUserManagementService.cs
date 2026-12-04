using System.Security.Claims;

namespace BakkahHolding.Application.Interfaces;

// This service's IMPLEMENTATION lives in the Infrastructure project (BakkahHolding.Infrastructure.Services.UserManagementService),
// not the usual Application/Services location. Reason: it genuinely needs UserManager<ApplicationUser>,
// RoleManager<IdentityRole> and the raw Identity Roles/UserRoles tables (via ApplicationDbContext) -
// all of which are defined in/require the Infrastructure project. Application cannot reference
// Infrastructure (Infrastructure already references Application for IUnitOfWork/IRepository), so the
// contract below is expressed with only Domain-agnostic types (primitives, ClaimsPrincipal, DTOs
// declared in this file) and the concrete implementation is registered from
// BakkahHolding.Infrastructure.DependencyInjection instead of the usual Application DI helper.
public interface IUserManagementService
{
    Task<(List<UserSummary> Users, int TotalUsers)> GetPagedUsersAsync(string? searchTerm, string? roleFilter, int page, int pageSize);

    Task<UserRoleEditInfo?> GetUserRoleEditInfoAsync(string userId);

    Task<(bool Success, string Message, bool RedirectToEdit)> UpdateUserRolesAsync(
        string userId, ClaimsPrincipal currentUser, List<(string RoleName, bool IsSelected)> roleSelections);

    Task<(bool Success, string Message)> DeactivateUserAsync(string userId, string? reason, ClaimsPrincipal currentUser);

    Task<(bool Success, string Message)> ReactivateUserAsync(string userId, ClaimsPrincipal currentUser);
}

public class UserSummary
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public List<string> Roles { get; set; } = new();
    public DateTime? CreatedAt { get; set; }
    public bool EmailConfirmed { get; set; }
    public bool IsActive { get; set; }
}

public class UserRoleEditInfo
{
    public string UserId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public List<(string RoleName, bool IsSelected)> Roles { get; set; } = new();
}
