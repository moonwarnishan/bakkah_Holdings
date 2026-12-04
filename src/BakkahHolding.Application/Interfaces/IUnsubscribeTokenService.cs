namespace BakkahHolding.Application.Interfaces;

/// <summary>Signed, tamper-proof newsletter unsubscribe tokens (proof that the caller received the email).</summary>
public interface IUnsubscribeTokenService
{
    string Create(string email);

    /// <summary>Returns the e-mail address the token was issued for, or null when the token is invalid.</summary>
    string? Validate(string? token);

    /// <summary>Time-limited token for the double opt-in confirmation link (proof the address owner clicked it).</summary>
    string CreateConfirmation(string email, string source);

    /// <summary>Returns (email, source) when the confirmation token is genuine and not expired, else null.</summary>
    (string Email, string Source)? ValidateConfirmation(string? token);
}
