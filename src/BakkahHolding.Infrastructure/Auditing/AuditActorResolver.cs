using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Auditing;

/// <summary>Fills the "who / from where" part of an audit row.</summary>
internal static class AuditActorResolver
{
    public const string SystemName = "System";
    public const string VisitorName = "Anonymous visitor";

    public static AuditLog NewEntry(ICurrentUserService currentUser, AuditActor actor) => new()
    {
        Timestamp = DateTime.UtcNow,
        UserId = actor.UserId,
        UserName = Truncate(actor.UserName, 256),
        UserEmail = Truncate(actor.Email, 256),
        UserRoles = Truncate(actor.Roles, 200),
        IpAddress = Truncate(currentUser.IpAddress, 64),
        UserAgent = Truncate(currentUser.UserAgent, 512),
        HttpMethod = Truncate(currentUser.HttpMethod, 10),
        RequestPath = Truncate(currentUser.RequestPath, 2048)
    };

    /// <summary>
    /// The current request's user with a readable name ("First Last"), looked up once per DbContext
    /// (one DbContext per request). Outside a request the actor is the system itself.
    /// </summary>
    public static async Task<AuditActor> ResolveAsync(ApplicationDbContext db, ICurrentUserService currentUser, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId == null)
        {
            return new AuditActor
            {
                UserName = currentUser.HttpMethod == null ? SystemName : VisitorName,
                Roles = currentUser.HttpMethod == null ? SystemName : "Visitor"
            };
        }

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == currentUser.UserId)
            .Select(u => new { u.FirstName, u.LastName, u.Email })
            .FirstOrDefaultAsync(ct);

        var fullName = user == null ? null : $"{user.FirstName} {user.LastName}".Trim();
        var name = string.IsNullOrWhiteSpace(fullName) ? (user?.Email ?? currentUser.UserName ?? currentUser.UserId) : fullName;

        var impersonator = currentUser.ImpersonatorEmail;
        if (!string.IsNullOrEmpty(impersonator))
        {
            name += $" (impersonated by {impersonator})";
        }

        return new AuditActor
        {
            UserId = currentUser.UserId,
            UserName = name,
            Email = user?.Email ?? currentUser.Email,
            Roles = string.Join(", ", currentUser.Roles)
        };
    }

    public static string? Truncate(string? value, int max) =>
        value == null || value.Length <= max ? value : value[..(max - 1)] + "…";
}
