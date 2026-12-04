using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Web.Security;

/// <summary>
/// SignInManager that writes every login, failed login, lockout and logout to the audit log,
/// whichever page or API performed it (login page, login modal, social login, ...).
/// Set <see cref="SuppressItemKey"/> in HttpContext.Items to skip logging for a request that
/// records the event itself (impersonation).
/// </summary>
public sealed class AuditingSignInManager : SignInManager<ApplicationUser>
{
    public const string SuppressItemKey = "Audit.SuppressSignIn";

    private readonly IAuditLogService _auditLog;
    private bool _refreshing;

    public AuditingSignInManager(
        UserManager<ApplicationUser> userManager,
        IHttpContextAccessor contextAccessor,
        IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory,
        IOptions<IdentityOptions> optionsAccessor,
        ILogger<SignInManager<ApplicationUser>> logger,
        IAuthenticationSchemeProvider schemes,
        IUserConfirmation<ApplicationUser> confirmation,
        IAuditLogService auditLog)
        : base(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
    {
        _auditLog = auditLog;
    }

    private bool Suppressed => Context.Items.ContainsKey(SuppressItemKey);

    /// <summary>
    /// Deactivated accounts may not sign in by any route. PasswordSignInAsync (login page, login
    /// modal) checks this and returns NotAllowed; previously only AccountController looked at IsActive,
    /// so /Identity/Account/Login still let banned users in.
    /// </summary>
    public override async Task<bool> CanSignInAsync(ApplicationUser user)
    {
        if (!user.IsActive) return false;
        return await base.CanSignInAsync(user);
    }

    /// <summary>
    /// Periodic cookie re-validation: treat a deactivated account like a changed security stamp, so
    /// existing login cookies (including ones issued before the account was deactivated) stop working.
    /// </summary>
    public override async Task<ApplicationUser?> ValidateSecurityStampAsync(ClaimsPrincipal? principal)
    {
        var user = await base.ValidateSecurityStampAsync(principal);
        return user is { IsActive: false } ? null : user;
    }

    public override async Task SignInWithClaimsAsync(ApplicationUser user, AuthenticationProperties? authenticationProperties, IEnumerable<Claim> additionalClaims)
    {
        // Backstop for direct SignInAsync calls (social login, cookie refresh), which skip
        // CanSignInAsync. Impersonation (Suppressed) may still open a deactivated account.
        if (!user.IsActive && !Suppressed)
        {
            Logger.LogWarning("Blocked sign-in of deactivated user {UserId}", user.Id);
            return;
        }

        var claims = additionalClaims as IList<Claim> ?? additionalClaims.ToList();
        await base.SignInWithClaimsAsync(user, authenticationProperties, claims);

        // RefreshSignInAsync (profile/password change) re-issues the cookie; that is not a login.
        if (_refreshing || Suppressed) return;

        var method = claims.Any(c => c.Type == "amr" && c.Value == "pwd") ? "password"
            : Context.Request.Path.StartsWithSegments("/api/FirebaseAuth") ? "Google/Facebook"
            : "account";

        await _auditLog.LogAsync(AuditActions.Login, "User", user.Id,
            $"{DisplayName(user)} signed in ({method})", null, await ActorAsync(user));
    }

    public override async Task RefreshSignInAsync(ApplicationUser user)
    {
        _refreshing = true;
        try { await base.RefreshSignInAsync(user); }
        finally { _refreshing = false; }
    }

    public override async Task<SignInResult> PasswordSignInAsync(string userName, string password, bool isPersistent, bool lockoutOnFailure)
    {
        var result = await base.PasswordSignInAsync(userName, password, isPersistent, lockoutOnFailure);
        if (result.Succeeded || Suppressed) return result;

        var user = await UserManager.FindByNameAsync(userName) ?? await UserManager.FindByEmailAsync(userName);
        var reason = result.IsLockedOut ? "account locked out"
            : result.IsNotAllowed ? "sign-in not allowed"
            : result.RequiresTwoFactor ? "two-factor code required"
            : user == null ? "unknown account" : "wrong password";

        var actor = user != null
            ? await ActorAsync(user)
            : new AuditActor { UserName = userName, Email = userName, Roles = "Visitor" };

        await _auditLog.LogAsync(result.RequiresTwoFactor ? AuditActions.Login : AuditActions.LoginFailed,
            "User", user?.Id,
            $"Failed sign-in for {userName}: {reason}",
            new { Attempted = userName, Reason = reason }, actor);

        return result;
    }

    public override async Task SignOutAsync()
    {
        ApplicationUser? user = null;
        if (!Suppressed && Context.User.Identity?.IsAuthenticated == true)
        {
            user = await UserManager.GetUserAsync(Context.User);
        }

        await base.SignOutAsync();

        if (user != null)
        {
            await _auditLog.LogAsync(AuditActions.Logout, "User", user.Id,
                $"{DisplayName(user)} signed out", null, await ActorAsync(user));
        }
    }

    private async Task<AuditActor> ActorAsync(ApplicationUser user) => new()
    {
        UserId = user.Id,
        UserName = DisplayName(user),
        Email = user.Email,
        Roles = string.Join(", ", await UserManager.GetRolesAsync(user))
    };

    public static string DisplayName(ApplicationUser user)
    {
        var name = $"{user.FirstName} {user.LastName}".Trim();
        return string.IsNullOrEmpty(name) ? user.Email ?? user.UserName ?? user.Id : name;
    }
}
