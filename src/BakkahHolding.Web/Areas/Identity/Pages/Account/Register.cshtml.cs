using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Helpers;

namespace BakkahHolding.Web.Areas.Identity.Pages.Account;

public class RegisterModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IUserStore<ApplicationUser> _userStore;
    private readonly ILogger<RegisterModel> _logger;

    public RegisterModel(
        UserManager<ApplicationUser> userManager,
        IUserStore<ApplicationUser> userStore,
        SignInManager<ApplicationUser> signInManager,
        ILogger<RegisterModel> logger)
    {
        _userManager = userManager;
        _userStore = userStore;
        _signInManager = signInManager;
        _logger = logger;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? ReturnUrl { get; set; }

    public IList<AuthenticationScheme> ExternalLogins { get; set; } = new List<AuthenticationScheme>();

    public class InputModel
    {
        // Step 1: Basic Information
        [Required(ErrorMessage = "public.auth.err.firstNameRequired")]
        [StringLength(50, ErrorMessage = "public.auth.err.nameTooLong")]
        [Display(Name = "First Name")]
        public string FirstName { get; set; } = string.Empty;

        [Required(ErrorMessage = "public.auth.err.lastNameRequired")]
        [StringLength(50, ErrorMessage = "public.auth.err.nameTooLong")]
        [Display(Name = "Last Name")]
        public string LastName { get; set; } = string.Empty;

        [Display(Name = "Date of Birth")]
        [DataType(DataType.Date)]
        public DateTime? DateOfBirth { get; set; }

        [Display(Name = "Gender")]
        public string? Gender { get; set; }

        [Display(Name = "National ID")]
        [StringLength(50)]
        public string? NationalId { get; set; }

        // Step 2: Contact Information
        [Required(ErrorMessage = "public.auth.err.emailRequired")]
        [EmailAddress(ErrorMessage = "public.auth.err.emailInvalid")]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "public.auth.err.phoneRequired")]
        [Phone(ErrorMessage = "public.auth.err.phoneInvalid")]
        [Display(Name = "Phone Number")]
        public string PhoneNumber { get; set; } = string.Empty;

        [Display(Name = "Address")]
        [StringLength(200)]
        public string? Address { get; set; }

        [Display(Name = "City")]
        [StringLength(100)]
        public string? City { get; set; }

        [Display(Name = "State")]
        [StringLength(100)]
        public string? State { get; set; }

        [Display(Name = "Zip Code")]
        [StringLength(20)]
        public string? ZipCode { get; set; }

        [Display(Name = "Country")]
        [StringLength(100)]
        public string? Country { get; set; }

        // Step 3: Security
        [Required(ErrorMessage = "public.auth.err.passwordRequired")]
        [StringLength(100, ErrorMessage = "public.auth.err.passwordLength", MinimumLength = 10)]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Display(Name = "Confirm Password")]
        [Compare("Password", ErrorMessage = "public.auth.err.passwordMismatch")]
        public string ConfirmPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "public.auth.err.termsRequired")]
        [Display(Name = "I agree to the Terms of Service and Privacy Policy")]
        public bool AgreeToTerms { get; set; }
    }

    public async Task OnGetAsync(string? returnUrl = null)
    {
        ReturnUrl = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        returnUrl = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/");
        ReturnUrl = returnUrl;
        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

        // [Required] on a bool accepts "false", so the terms checkbox is enforced here.
        if (!Input.AgreeToTerms)
            ModelState.AddModelError("Input.AgreeToTerms", "public.auth.err.termsRequired");

        if (ModelState.IsValid)
        {
            DateTime? dateOfBirthUtc = Input.DateOfBirth.HasValue
                ? Input.DateOfBirth.Value
                : null;

            var user = new ApplicationUser
            {
                UserName = Input.Email,
                Email = Input.Email,
                FirstName = Input.FirstName,
                LastName = Input.LastName,
                PhoneNumber = Input.PhoneNumber,
                DateOfBirth = dateOfBirthUtc,
                Gender = Input.Gender,
                NationalId = Input.NationalId,
                Address = Input.Address,
                City = Input.City,
                State = Input.State,
                ZipCode = Input.ZipCode,
                Country = Input.Country,
                EmailConfirmed = true // Auto-confirm for now
            };

            var result = await _userManager.CreateAsync(user, Input.Password);

            if (result.Succeeded)
            {
                _logger.LogInformation("User created a new account with password.");

                // Assign default User role
                await _userManager.AddToRoleAsync(user, "User");
                // Auto-confirmed without proof of the mailbox: flag it so no lead is linked/converted onto it.
                await BakkahHolding.Infrastructure.Data.EmailProof.MarkUnverifiedAsync(_userManager, user);

                await _signInManager.SignInAsync(user, isPersistent: false);
                return LocalRedirect(returnUrl);
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Code switch
                {
                    "DuplicateUserName" or "DuplicateEmail" => "public.auth.err.duplicate",
                    "InvalidEmail" or "InvalidUserName" => "public.auth.err.emailInvalid",
                    "PasswordTooShort" => "public.auth.err.passwordLength",
                    _ when error.Code.StartsWith("Password", StringComparison.Ordinal) => "public.auth.err.passwordWeak",
                    _ => "public.auth.err.generic"
                });
            }
        }

        // If we got this far, something failed, redisplay form
        return Page();
    }
}
