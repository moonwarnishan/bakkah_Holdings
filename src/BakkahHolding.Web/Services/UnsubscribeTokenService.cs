using Microsoft.AspNetCore.DataProtection;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Services;

/// <summary>Newsletter unsubscribe tokens protected with ASP.NET Data Protection (tamper-proof, no expiry).</summary>
public sealed class UnsubscribeTokenService : IUnsubscribeTokenService
{
    private readonly IDataProtector _protector;

    public UnsubscribeTokenService(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("BakkahHolding.Newsletter.Unsubscribe.v1");
        _confirm = provider.CreateProtector("BakkahHolding.Newsletter.Confirm.v1").ToTimeLimitedDataProtector();
    }

    private readonly ITimeLimitedDataProtector _confirm;

    public string CreateConfirmation(string email, string source) =>
        Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(
            _confirm.Protect(email.Trim().ToLowerInvariant() + "\n" + source, TimeSpan.FromDays(3))));

    public (string Email, string Source)? ValidateConfirmation(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 1000) return null;
        try
        {
            var raw = System.Text.Encoding.UTF8.GetString(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(token));
            var parts = _confirm.Unprotect(raw).Split('\n', 2);
            return parts.Length == 2 ? (parts[0], parts[1]) : null;
        }
        catch
        {
            return null;
        }
    }

    public string Create(string email) =>
        Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
            System.Text.Encoding.UTF8.GetBytes(_protector.Protect(email.Trim().ToLowerInvariant())));

    public string? Validate(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 1000) return null;
        try
        {
            var raw = System.Text.Encoding.UTF8.GetString(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(token));
            return _protector.Unprotect(raw);
        }
        catch
        {
            return null;
        }
    }
}
