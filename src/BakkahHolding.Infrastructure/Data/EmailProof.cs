using System.Security.Claims;
using Microsoft.AspNetCore.Identity;

namespace BakkahHolding.Infrastructure.Data;

/// <summary>
/// Accounts created by self-registration without an email-confirmation round trip are flagged "unverified" with a user claim, even
/// when EmailConfirmed is true (so the customer can still sign in). Lead account-linking and conversion treat such accounts as NOT
/// owning their address. The flag is cleared when the address is really proven (token confirmation or a verified social login).
/// </summary>
public static class EmailProof
{
    public const string UnverifiedClaimType = "bakkah:email-unverified";

    public static async Task<bool> IsUnverifiedAsync(UserManager<ApplicationUser> users, ApplicationUser user)
    {
        if (!user.EmailConfirmed) return true;
        var claims = await users.GetClaimsAsync(user);
        return claims.Any(c => c.Type == UnverifiedClaimType);
    }

    public static Task MarkUnverifiedAsync(UserManager<ApplicationUser> users, ApplicationUser user) =>
        users.AddClaimAsync(user, new Claim(UnverifiedClaimType, "1"));

    public static async Task ClearAsync(UserManager<ApplicationUser> users, ApplicationUser user)
    {
        var claims = await users.GetClaimsAsync(user);
        foreach (var c in claims.Where(c => c.Type == UnverifiedClaimType).ToList())
            await users.RemoveClaimAsync(user, c);
    }
}
