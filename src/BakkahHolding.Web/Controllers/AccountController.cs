using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using System.ComponentModel.DataAnnotations;

using BakkahHolding.Web.Startup;

namespace BakkahHolding.Web.Controllers;

public class AccountController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IEmailValidationService _emailValidationService;
    private readonly IEmailService _emailService;
    private readonly ILogger<AccountController> _logger;
    private readonly ISiteSettings _site;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        IEmailValidationService emailValidationService,
        IEmailService emailService,
        ILogger<AccountController> logger,
        ISiteSettings site)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _emailValidationService = emailValidationService;
        _emailService = emailService;
        _logger = logger;
        _site = site;
    }


    /// <summary>Absolute link built from the configured site URL, never the request Host header (host-header poisoning).</summary>
    private string SiteLink(string action, object values) =>
        BakkahHolding.Application.Services.SettingsCms.SiteBrand.BaseUrl(_site.Current) + (Url.Action(action, "Account", values) ?? "/");
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginViewModel model)
    {
        _logger.LogInformation("Login attempt for email: {Email}", model.Email);

        if (!ModelState.IsValid)
        {
            _logger.LogWarning("Login failed: Invalid model state for {Email}", model.Email);
            return Json(new { success = false, message = AppConstants.Messages.FillRequiredFields });
        }

        // Block disposable emails from logging in
        if (_emailValidationService.IsDisposableEmail(model.Email))
        {
            _logger.LogWarning("Login blocked: Disposable email attempted login - {Email}", model.Email);
            return Json(new { success = false, message = "Accounts with disposable/temporary email addresses are not allowed." });
        }

        // Look the user up (needed for permissions after sign-in); unknown email gets the generic message
        var user = await _userManager.FindByEmailAsync(model.Email);
        if (user == null)
        {
            _logger.LogWarning("Login failed: User not found for {Email}", model.Email);
            return Json(new { success = false, message = AppConstants.Messages.InvalidCredentials });
        }

        var result = await _signInManager.PasswordSignInAsync(
            model.Email,
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (result.Succeeded && !user.IsActive)
        {
            // The deactivated state is disclosed only after the credentials verified (no enumeration,
            // and failed guesses against deactivated accounts count toward lockout like any other).
            await _signInManager.SignOutAsync();
            _logger.LogWarning("Login refused: account deactivated for {Email}", model.Email);
            return Json(new { success = false, message = "Your account has been deactivated. Please contact support for assistance." });
        }

        if (result.Succeeded)
        {
            var permissions = await HttpContext.RequestServices.GetRequiredService<BakkahHolding.Application.Interfaces.IPermissionService>()
                .GetUserPermissionsAsync(user.Id);

            // If returnUrl is provided and valid, use it; otherwise, redirect based on role
            string redirectUrl;
            if (!string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
            {
                // Special handling for property creation - redirect to appropriate area based on role
                if (model.ReturnUrl.Contains("/Properties/Create"))
                {
                    redirectUrl = BakkahHolding.Web.Security.LandingPages.CreateListing(permissions);
                }
                // Check if user has permission to access the return URL
                else if (model.ReturnUrl.Contains("/Admin/"))
                {
                    var canAccessAdmin = permissions.Contains(Permissions.Dashboard.View);
                    redirectUrl = canAccessAdmin ? model.ReturnUrl : AppConstants.Routes.UserDashboard;
                }
                else if (model.ReturnUrl.Contains("/Agent/"))
                {
                    var canAccessAgent = permissions.Contains(Permissions.Agent.Dashboard);
                    redirectUrl = canAccessAgent ? model.ReturnUrl : AppConstants.Routes.UserDashboard;
                }
                else if (model.ReturnUrl.Contains("/User/"))
                {
                    // User area - all authenticated users can access, but redirect based on role for better UX
                    redirectUrl = model.ReturnUrl;
                }
                else
                {
                    // Public URLs, use as-is
                    redirectUrl = model.ReturnUrl;
                }
            }
            else
            {
                // Land on the highest dashboard the user's permissions allow (back-office > agent > account)
                redirectUrl = BakkahHolding.Web.Security.LandingPages.For(permissions);
            }

            _logger.LogInformation("User {Email} logged in successfully. Redirecting to {RedirectUrl}", model.Email, redirectUrl);
            return Json(new { success = true, redirectUrl });
        }

        if (result.IsLockedOut)
        {
            _logger.LogWarning("User {Email} account locked out due to too many failed attempts", model.Email);
            return Json(new { success = false, message = AppConstants.Messages.AccountLockedOut });
        }

        _logger.LogWarning("Login failed: Invalid password for {Email}", model.Email);
        return Json(new { success = false, message = AppConstants.Messages.InvalidCredentials });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterViewModel model)
    {
        _logger.LogInformation("Registration attempt for email: {Email}", model.Email);

        if (!ModelState.IsValid)
        {
            var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
            _logger.LogWarning("Registration failed: Invalid model state - {Errors}", string.Join(", ", errors));
            return Json(new { success = false, message = string.Join(" ", errors) });
        }

        // Validate email format
        if (!_emailValidationService.IsValidEmailFormat(model.Email))
        {
            _logger.LogWarning("Registration failed: Invalid email format - {Email}", model.Email);
            return Json(new { success = false, message = "Please enter a valid email address." });
        }

        // Check for disposable/spam email
        if (_emailValidationService.IsDisposableEmail(model.Email))
        {
            _logger.LogWarning("Registration blocked: Disposable email detected - {Email}", model.Email);
            return Json(new { success = false, message = "Disposable/temporary email addresses are not allowed. Please use a permanent email address." });
        }

        // Check if email already exists
        var existingUser = await _userManager.FindByEmailAsync(model.Email);
        if (existingUser != null)
        {
            _logger.LogWarning("Registration failed: Email already exists - {Email}", model.Email);
            return Json(new { success = false, message = "An account with this email already exists. Please login or use a different email." });
        }

        // Validate password
        if (model.Password != model.ConfirmPassword)
        {
            _logger.LogWarning("Registration failed: Passwords do not match for {Email}", model.Email);
            return Json(new { success = false, message = "Passwords do not match." });
        }

        if (model.Password.Length < 6)
        {
            return Json(new { success = false, message = "Password must be at least 6 characters long." });
        }

        // Validate required fields
        if (string.IsNullOrWhiteSpace(model.FirstName) || string.IsNullOrWhiteSpace(model.LastName))
        {
            return Json(new { success = false, message = "First name and last name are required." });
        }

        if (string.IsNullOrWhiteSpace(model.PhoneNumber))
        {
            return Json(new { success = false, message = "Phone number is required." });
        }

        var smtpConfigured = await _emailService.IsSmtpConfiguredAsync();

        var user = new ApplicationUser
        {
            UserName = model.Email,
            Email = model.Email,
            FirstName = model.FirstName.Trim(),
            LastName = model.LastName.Trim(),
            PhoneNumber = model.PhoneNumber.Trim(),
            Address = model.Address?.Trim(),
            City = model.City?.Trim(),
            State = model.State?.Trim(),
            ZipCode = model.ZipCode?.Trim(),
            Country = model.Country?.Trim(),
            DateOfBirth = model.DateOfBirth,
            Gender = model.Gender,
            NationalId = model.NationalId?.Trim(),
            EmailConfirmed = !smtpConfigured, // Auto-confirm if SMTP not set up
            IsActive = true
        };

        var result = await _userManager.CreateAsync(user, model.Password);

        if (result.Succeeded)
        {
            await _userManager.AddToRoleAsync(user, "User");
            // Without SMTP the account is auto-confirmed with no proof of the mailbox: flag it; leads link only after real verification.
            if (!smtpConfigured) await BakkahHolding.Infrastructure.Data.EmailProof.MarkUnverifiedAsync(_userManager, user);
            _logger.LogInformation("User {Email} registered successfully", model.Email);

            if (smtpConfigured)
            {
                // Send verification email
                var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                var verificationLink = SiteLink("VerifyEmail", new { email = user.Email, token });

                var emailSent = await _emailService.SendVerificationEmailAsync(user.Email!, user.FirstName, verificationLink!);

                if (!emailSent)
                {
                    // Email failed — auto-confirm so user isn't locked out
                    await _userManager.ConfirmEmailAsync(user, token);
                    await _signInManager.SignInAsync(user, isPersistent: false);
                    _logger.LogWarning("Verification email failed for {Email}, auto-confirmed account", user.Email);
                    return Json(new { success = true, redirectUrl = "/User/Dashboard" });
                }

                return Json(new {
                    success = true,
                    requiresVerification = true,
                    message = "Registration successful! Please check your email and click the verification link before logging in."
                });
            }
            else
            {
                // SMTP not configured — auto sign in immediately
                await _signInManager.SignInAsync(user, isPersistent: false);
                return Json(new { success = true, redirectUrl = "/User/Dashboard" });
            }
        }

        var errorMessages = result.Errors.Select(e => e.Description);
        _logger.LogWarning("Registration failed for {Email}: {Errors}", model.Email, string.Join(", ", errorMessages));
        return Json(new { success = false, message = string.Join(" ", errorMessages) });
    }

    [HttpGet]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> CheckEmailExists(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Json(new { exists = false });
        }

        var existingUser = await _userManager.FindByEmailAsync(email);
        return Json(new { exists = existingUser != null });
    }

    [HttpGet]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public IActionResult CheckEmailDisposable(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Json(new { isDisposable = false });
        }

        var isDisposable = _emailValidationService.IsDisposableEmail(email);
        return Json(new { isDisposable });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordViewModel model)
    {
        _logger.LogInformation("Password reset requested for email: {Email}", model.Email);

        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(model.Email))
        {
            return Json(new { success = false, message = "Please enter a valid email address." });
        }

        // Check if SMTP is configured
        if (!await _emailService.IsSmtpConfiguredAsync())
        {
            _logger.LogWarning("Password reset requested but SMTP is not configured");
            return Json(new { success = false, message = "Email service is not configured. Please contact support." });
        }

        var user = await _userManager.FindByEmailAsync(model.Email);
        if (user == null)
        {
            // Don't reveal that the user does not exist
            _logger.LogWarning("Password reset requested for non-existent email: {Email}", model.Email);
            return Json(new { success = true, message = "If an account with this email exists, you will receive a password reset link shortly." });
        }

        if (!user.IsActive)
        {
            _logger.LogWarning("Password reset requested for deactivated account: {Email}", model.Email);
            return Json(new { success = true, message = "If an account with this email exists, you will receive a password reset link shortly." });
        }

        // Generate password reset token
        var token = await _userManager.GeneratePasswordResetTokenAsync(user);

        // Generate reset link
        var resetLink = SiteLink("ResetPassword", new { email = user.Email, token = token });

        _logger.LogInformation("Password reset link generated for {Email}", model.Email);

        // Send email with reset link
        var emailSent = await _emailService.SendPasswordResetEmailAsync(
            user.Email!,
            user.FirstName ?? "User",
            resetLink!);

        if (emailSent)
        {
            _logger.LogInformation("Password reset email sent successfully to {Email}", model.Email);
        }
        else
        {
            _logger.LogError("Failed to send password reset email to {Email}", model.Email);
        }

        return Json(new {
            success = true,
            message = "If an account with this email exists, you will receive a password reset link shortly."
        });
    }

    [HttpGet]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public IActionResult ResetPassword(string email, string token)
    {
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(token))
        {
            return RedirectToAction("Index", "Home");
        }

        var model = new ResetPasswordViewModel { Email = email, Token = token };
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordViewModel model)
    {
        _logger.LogInformation("Password reset attempt for email: {Email}", model.Email);

        if (!ModelState.IsValid)
        {
            return Json(new { success = false, message = "Please fill in all required fields." });
        }

        if (model.Password != model.ConfirmPassword)
        {
            return Json(new { success = false, message = "Passwords do not match." });
        }

        var user = await _userManager.FindByEmailAsync(model.Email);
        if (user == null)
        {
            _logger.LogWarning("Password reset failed: User not found for {Email}", model.Email);
            return Json(new { success = false, message = "Invalid password reset request." });
        }

        var result = await _userManager.ResetPasswordAsync(user, model.Token, model.Password);
        if (result.Succeeded)
        {
            _logger.LogInformation("Password reset successful for {Email}", model.Email);
            return Json(new { success = true, message = "Your password has been reset successfully. You can now login with your new password." });
        }

        var errors = result.Errors.Select(e => e.Description);
        _logger.LogWarning("Password reset failed for {Email}: {Errors}", model.Email, string.Join(", ", errors));
        return Json(new { success = false, message = string.Join(" ", errors) });
    }

    [HttpGet]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> VerifyEmail(string email, string token)
    {
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(token))
            return RedirectToAction("Index", "Home");

        var user = await _userManager.FindByEmailAsync(email);
        if (user == null)
            return View("VerifyEmailResult", (object)"Invalid verification link.");

        if (user.EmailConfirmed)
            return View("VerifyEmailResult", (object)"success");

        var result = await _userManager.ConfirmEmailAsync(user, token);
        if (result.Succeeded)
        {
            _logger.LogInformation("Email verified for {Email}", email);
            await BakkahHolding.Web.Helpers.LeadAccountLinkExtensions.TryLinkLeadAccountAsync(HttpContext, user);
            await _signInManager.SignInAsync(user, isPersistent: false);
            return View("VerifyEmailResult", (object)"success");
        }

        return View("VerifyEmailResult", (object)$"expired:{email}");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.Authorization.Authorize]
    public async Task<IActionResult> SendVerificationReminder()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null || user.EmailConfirmed)
            return Json(new { success = false, message = "Already verified." });

        var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        var verificationLink = SiteLink("VerifyEmail", new { email = user.Email, token });
        var emailSent = await _emailService.SendVerificationEmailAsync(user.Email!, user.FirstName, verificationLink!);

        if (!emailSent)
            return Json(new { success = false, message = "Failed to send email. Please try again later." });

        _logger.LogInformation("Verification reminder sent to {Email}", user.Email);
        return Json(new { success = true, message = "Verification email sent! Please check your inbox." });
    }

    [HttpGet]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public IActionResult ResendVerification(string email)
    {
        return View("ResendVerification", (object)email);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> ResendVerification(string email, string dummy = "")
    {
        if (string.IsNullOrEmpty(email))
            return RedirectToAction("Index", "Home");

        var user = await _userManager.FindByEmailAsync(email);
        if (user == null || user.EmailConfirmed)
            return View("VerifyEmailResult", (object)"success");

        var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        var verificationLink = SiteLink("VerifyEmail", new { email, token });
        var emailSent = await _emailService.SendVerificationEmailAsync(user.Email!, user.FirstName, verificationLink!);

        if (!emailSent)
        {
            _logger.LogWarning("Resend verification email failed for {Email}", email);
            return View("VerifyEmailResult", (object)"emailfailed");
        }

        _logger.LogInformation("Verification email resent to {Email}", email);
        return View("VerifyEmailResult", (object)"resent");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> Logout()
    {
        var userName = User.Identity?.Name;
        await _signInManager.SignOutAsync();
        // Drop the whole session, including any impersonation state ("OriginalUserId"). Otherwise the
        // next person on a shared computer could POST StopImpersonating and be signed in as the admin.
        HttpContext.Session.Clear();
        _logger.LogInformation("User {UserName} logged out", userName);
        return RedirectToAction("Index", "Home");
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public IActionResult AccessDenied()
    {
        _logger.LogWarning("Access denied for user {UserName}", User.Identity?.Name);
        // There is no view of its own: the branded 403 page lives at /access-denied.
        return Redirect(FoundationServiceExtensions.AccessDeniedPath);
    }
}

public class LoginViewModel
{
    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Invalid email address")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required")]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}

public class RegisterViewModel
{
    [Required(ErrorMessage = "First name is required")]
    [StringLength(50, ErrorMessage = "First name cannot exceed 50 characters")]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Last name is required")]
    [StringLength(50, ErrorMessage = "Last name cannot exceed 50 characters")]
    public string LastName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Invalid email address")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phone number is required")]
    [Phone(ErrorMessage = "Invalid phone number")]
    public string PhoneNumber { get; set; } = string.Empty;

    [StringLength(200)]
    public string? Address { get; set; }

    [StringLength(100)]
    public string? City { get; set; }

    [StringLength(100)]
    public string? State { get; set; }

    [StringLength(20)]
    public string? ZipCode { get; set; }

    [StringLength(100)]
    public string? Country { get; set; }

    public DateTime? DateOfBirth { get; set; }

    [StringLength(20)]
    public string? Gender { get; set; }

    [StringLength(50)]
    public string? NationalId { get; set; }

    [Required(ErrorMessage = "Password is required")]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters")]
    [RegularExpression(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d).{6,}$",
        ErrorMessage = "Password must contain at least one uppercase letter, one lowercase letter, and one number")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please confirm your password")]
    [Compare("Password", ErrorMessage = "Passwords do not match")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public class ForgotPasswordViewModel
{
    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Invalid email address")]
    public string Email { get; set; } = string.Empty;
}

public class ResetPasswordViewModel
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    public string Token { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required")]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please confirm your password")]
    [Compare("Password", ErrorMessage = "Passwords do not match")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
