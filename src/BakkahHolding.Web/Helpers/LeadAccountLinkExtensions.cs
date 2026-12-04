using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Web.Helpers;

/// <summary>
/// LM5: one-line hook for the sign-up / email-confirmation / social-login code. Links every existing lead whose VERIFIED email (or verified
/// phone) matches the account (ILeadConversionService.LinkUserAccountAsync re-checks that the email is confirmed). Never throws: a CRM
/// problem must not break registration or login.
/// </summary>
public static class LeadAccountLinkExtensions
{
    public static async Task TryLinkLeadAccountAsync(this HttpContext http, ApplicationUser user)
    {
        try
        {
            var conversion = http.RequestServices.GetService<ILeadConversionService>();
            if (conversion == null || string.IsNullOrEmpty(user.Id)) return;
            await conversion.LinkUserAccountAsync(user.Id, user.Email, user.PhoneNumber, http.RequestAborted);
        }
        catch (Exception ex)
        {
            http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("Leads.AccountLink")
                .LogWarning("Linking leads to user {UserId} failed: {Type}", user.Id, ex.GetType().Name);
        }
    }
}
