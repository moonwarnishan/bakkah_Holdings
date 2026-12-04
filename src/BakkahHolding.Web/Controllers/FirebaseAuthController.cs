using FirebaseAdmin.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Services;

namespace BakkahHolding.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class FirebaseAuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly FirebaseAdminService _firebase;
    private readonly ILogger<FirebaseAuthController> _logger;

    public FirebaseAuthController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        FirebaseAdminService firebase,
        ILogger<FirebaseAuthController> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _firebase = firebase;
        _logger = logger;
    }

    [HttpPost("social-login")]
    public async Task<IActionResult> SocialLogin([FromBody] SocialLoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.IdToken))
            return BadRequest(new { success = false, message = "Invalid request." });

        // Firebase Admin is initialised lazily; if the configuration is missing or invalid the
        // rest of the site keeps working and only social login reports itself unavailable.
        var firebaseAuth = _firebase.GetAuth();
        if (firebaseAuth == null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { success = false, message = "Social login is temporarily unavailable. Please sign in with your email and password." });
        }

        try
        {
            // Verify Firebase ID token
            var decoded = await firebaseAuth.VerifyIdTokenAsync(request.IdToken);

            // Accounts are matched by email below, so the email must be one the provider vouches for.
            // The site only offers Google sign-in (Google returns confirmed emails). Tokens from any
            // other Firebase sign-in method (Facebook, email/password via the public web API key, ...)
            // are refused: they could claim someone else's address, such as an admin's.
            var signInProvider = GetSignInProvider(decoded.Claims);
            if (signInProvider == null)
            {
                // Claim not readable: fall back to the providers Firebase has on record for this user.
                var rec = await firebaseAuth.GetUserAsync(decoded.Uid);
                signInProvider = rec.ProviderData
                    .Select(p => p.ProviderId)
                    .FirstOrDefault(id => id == "google.com");
            }
            if (signInProvider != "google.com")
            {
                _logger.LogWarning("Social login rejected: provider {Provider} is not Google (uid {Uid})",
                    signInProvider ?? "unknown", decoded.Uid);
                return StatusCode(StatusCodes.Status403Forbidden,
                    new { success = false, message = "Please sign in with Google, or use your email and password." });
            }

            decoded.Claims.TryGetValue("email", out var emailObj);
            decoded.Claims.TryGetValue("name", out var nameObj);

            var email = emailObj?.ToString();
            var fullName = nameObj?.ToString() ?? "";

            // Facebook sign-ins often carry no "email" claim in the ID token even though the
            // provider returned one; read it from the Firebase user record (server-side, trusted).
            if (string.IsNullOrEmpty(email))
            {
                var record = await firebaseAuth.GetUserAsync(decoded.Uid);
                email = record.Email
                    ?? record.ProviderData.Select(p => p.Email).FirstOrDefault(e => !string.IsNullOrEmpty(e));
                if (string.IsNullOrEmpty(fullName))
                    fullName = record.DisplayName
                        ?? record.ProviderData.Select(p => p.DisplayName).FirstOrDefault(n => !string.IsNullOrEmpty(n))
                        ?? "";
            }

            var nameParts = fullName.Trim().Split(' ', 2);
            var firstName = nameParts[0];
            var lastName = nameParts.Length > 1 ? nameParts[1] : "";

            if (string.IsNullOrEmpty(email))
            {
                _logger.LogWarning("Social login rejected: no email for Firebase user {Uid} (provider {Provider})",
                    decoded.Uid, decoded.Claims.TryGetValue("firebase", out var fb) ? fb : null);
                return BadRequest(new { success = false, message = "Your social account did not share an email address. Please allow email access or sign up with email and password." });
            }

            // Find or create the user
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    FirstName = firstName,
                    LastName = lastName,
                    EmailConfirmed = true
                };

                var createResult = await _userManager.CreateAsync(user);
                if (!createResult.Succeeded)
                {
                    var errors = string.Join(", ", createResult.Errors.Select(e => e.Description));
                    return BadRequest(new { success = false, message = errors });
                }

                await _userManager.AddToRoleAsync(user, AppConstants.Roles.User);
                await BakkahHolding.Web.Helpers.LeadAccountLinkExtensions.TryLinkLeadAccountAsync(HttpContext, user);
            }

            else if (await BakkahHolding.Infrastructure.Data.EmailProof.IsUnverifiedAsync(_userManager, user))
            {
                // Pre-account-takeover defence: a local account that was registered with this address but never
                // verified may be held by someone else. Drop its password and invalidate every existing session
                // before the verified social identity takes it over.
                if (await _userManager.HasPasswordAsync(user))
                    await _userManager.RemovePasswordAsync(user);
                user.EmailConfirmed = true;
                await _userManager.UpdateAsync(user);
                await BakkahHolding.Infrastructure.Data.EmailProof.ClearAsync(_userManager, user);
                await _userManager.UpdateSecurityStampAsync(user);
                await BakkahHolding.Web.Helpers.LeadAccountLinkExtensions.TryLinkLeadAccountAsync(HttpContext, user);
                _logger.LogWarning("Unconfirmed local account {Email} claimed via social login; password removed", email);
            }

            if (!user.IsActive)
            {
                _logger.LogWarning("Social login rejected for deactivated user {Email}", email);
                return StatusCode(StatusCodes.Status403Forbidden,
                    new { success = false, message = "This account has been deactivated. Please contact support." });
            }

            await _signInManager.SignInAsync(user, isPersistent: false);

            // Determine redirect from the user's permissions (works for custom roles too)
            var permissions = await HttpContext.RequestServices.GetRequiredService<BakkahHolding.Application.Interfaces.IPermissionService>()
                .GetUserPermissionsAsync(user.Id);
            var redirectUrl = BakkahHolding.Web.Security.LandingPages.For(permissions);

            return Ok(new { success = true, redirectUrl });
        }
        catch (FirebaseAuthException)
        {
            return Unauthorized(new { success = false, message = "Invalid or expired token. Please try again." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Social login failed");
            return StatusCode(500, new { success = false, message = "An error occurred while signing you in. Please try again." });
        }
    }

    /// <summary>
    /// Reads firebase.sign_in_provider ("google.com", "facebook.com", "password", ...) from the
    /// verified token. The nested "firebase" claim arrives as a dictionary or a JSON object
    /// depending on the SDK's deserializer, so handle both.
    /// </summary>
    private static string? GetSignInProvider(IReadOnlyDictionary<string, object> claims)
    {
        if (!claims.TryGetValue("firebase", out var fb) || fb == null) return null;

        if (fb is IDictionary<string, object> dict)
            return dict.TryGetValue("sign_in_provider", out var p) ? p?.ToString() : null;

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(fb.ToString() ?? "{}");
            return doc.RootElement.TryGetProperty("sign_in_provider", out var el) ? el.GetString() : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

public class SocialLoginRequest
{
    public string IdToken { get; set; } = string.Empty;
}
