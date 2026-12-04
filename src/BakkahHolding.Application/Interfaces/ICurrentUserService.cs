namespace BakkahHolding.Application.Interfaces;

/// <summary>Who is making the current request, and from where. All values are null outside a request.</summary>
public interface ICurrentUserService
{
    string? UserId { get; }
    string? UserName { get; }
    string? Email { get; }
    IReadOnlyList<string> Roles { get; }
    bool IsAuthenticated { get; }

    /// <summary>Email of the admin who is impersonating the current user, if any.</summary>
    string? ImpersonatorEmail { get; }

    string? IpAddress { get; }
    string? UserAgent { get; }
    string? HttpMethod { get; }
    string? RequestPath { get; }
}
