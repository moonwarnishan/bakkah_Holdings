using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;

namespace BakkahHolding.Web.Areas.Identity.Pages.Account;

public class LoginModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<LoginModel> _logger;
    private readonly IPermissionService _permissions;

    public LoginModel(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        ILogger<LoginModel> logger,
        IPermissionService permissions)
    {
        _permissions = permissions;
        _signInManager = signInManager;
        _userManager = userManager;
        _logger = logger;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public IList<AuthenticationScheme> ExternalLogins { get; set; } = new List<AuthenticationScheme>();

    public string? ReturnUrl { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public class InputModel
    {
        [Required(ErrorMessage = "public.auth.err.emailRequired")]
        [EmailAddress(ErrorMessage = "public.auth.err.emailInvalid")]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "public.auth.err.passwordRequired")]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Remember me")]
        public bool RememberMe { get; set; }
    }

    public async Task OnGetAsync(string? returnUrl = null)
    {
        if (!string.IsNullOrEmpty(ErrorMessage))
        {
            ModelState.AddModelError(string.Empty, ErrorMessage);
        }

        returnUrl = SafeReturnUrl(returnUrl);

        // Clear the existing external cookie to ensure a clean login process
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

        ReturnUrl = returnUrl;
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        returnUrl = SafeReturnUrl(returnUrl);
        ReturnUrl = returnUrl;

        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

        if (ModelState.IsValid)
        {
            // lockoutOnFailure must be true or the Identity lockout policy configured in Program.cs
            // never counts failed attempts, leaving the login form open to password guessing.
            var result = await _signInManager.PasswordSignInAsync(Input.Email, Input.Password, Input.RememberMe, lockoutOnFailure: true);

            if (result.Succeeded)
            {
                _logger.LogInformation("User logged in.");

                if (!string.IsNullOrEmpty(returnUrl) && returnUrl != "/" && Url.IsLocalUrl(returnUrl))
                    return LocalRedirect(returnUrl);

                // Send the user to the dashboard their permissions allow (not by role name).
                var user = await _userManager.FindByEmailAsync(Input.Email);
                if (user != null)
                {
                    var perms = await _permissions.GetUserPermissionsAsync(user.Id);
                    if (perms.Contains(Permissions.Dashboard.View))
                        return RedirectToAction("Index", "Dashboard", new { area = "Admin" });
                    if (perms.Contains(Permissions.Agent.Dashboard))
                        return RedirectToAction("Index", "Dashboard", new { area = "Agent" });
                    return RedirectToAction("Index", "Dashboard", new { area = "User" });
                }

                return LocalRedirect(returnUrl);
            }

            if (result.RequiresTwoFactor)
            {
                return RedirectToPage("./LoginWith2fa", new { ReturnUrl = returnUrl, RememberMe = Input.RememberMe });
            }

            if (result.IsLockedOut)
            {
                _logger.LogWarning("User account locked out after repeated failed logins.");
                ModelState.AddModelError(string.Empty, "public.auth.err.locked");
                return Page();
            }
            else
            {
                ModelState.AddModelError(string.Empty, "public.auth.err.invalidLogin");
                return Page();
            }
        }

        // If we got this far, something failed, redisplay form
        return Page();
    }

    private string SafeReturnUrl(string? returnUrl)
        => !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/");
}
