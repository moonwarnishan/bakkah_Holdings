namespace BakkahHolding.Domain.Constants;

/// <summary>
/// Identity role names. SuperAdmin is protected: it cannot be edited or deleted and bypasses every
/// permission check. All other roles are data (admins can create more); these constants are only the
/// roles the system seeds and refers to in code.
/// </summary>
public static class RoleNames
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Agent = "Agent";
    public const string User = "User";
    public const string ServiceProvider = "ServiceProvider";
    public const string Accountant = "Accountant";

    /// <summary>Legacy role name used before the permission system. Seeder renames it to SuperAdmin.</summary>
    public const string LegacyAdmin = "Admin";

    public static readonly string[] SystemRoles = { SuperAdmin, Agent, User, ServiceProvider, Accountant };

    /// <summary>Claim type stored in AspNetRoleClaims for a granted permission.</summary>
    public const string PermissionClaimType = "permission";

    public static bool IsProtected(string? roleName) =>
        string.Equals(roleName, SuperAdmin, StringComparison.OrdinalIgnoreCase);
}
