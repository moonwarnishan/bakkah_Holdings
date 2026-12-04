using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Common;

/// <summary>
/// Agent profiles that must never appear on public pages (agent list, agent profile, home page,
/// counts, sitemap): owner-only profiles (people who list a property but are not agents).
/// Only hides them from the public site — their accounts, roles and listings are untouched and
/// they remain visible and editable in the admin panel.
/// </summary>
public static class PublicAgentFilter
{
    /// <summary>
    /// Bio given to the profile the site creates automatically when an ordinary user (not an agent)
    /// lists a property. Those people are owners, not agents, so they never appear in agent lists.
    /// Approving an agent application replaces it.
    /// </summary>
    public const string OwnerProfileBio = "Property Owner";

    public static bool IsOwnerProfile(string? bio) =>
        string.Equals(bio?.Trim(), OwnerProfileBio, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when the profile belongs to a property owner rather than an agent: it still has the
    /// auto-created owner bio AND its account does not hold the Agent role. Profiles created that
    /// way before someone became an agent keep the old bio, so the role is what decides.
    /// </summary>
    public static bool IsOwnerOnly(string? bio, string? email, ISet<string> agentRoleEmails) =>
        IsOwnerProfile(bio) && (string.IsNullOrWhiteSpace(email) || !agentRoleEmails.Contains(email.Trim()));

    public static bool IsPubliclyVisible(Agent agent, ISet<string> agentRoleEmails) =>
        !IsOwnerOnly(agent.Bio, agent.Email, agentRoleEmails)
        && IsPubliclyVisible(agent.Name, agent.Email, agent.Phone, agent.WhatsApp);

    /// <summary>
    /// Kept for callers that only have contact fields. Nobody is hidden by name, e-mail or phone any more:
    /// visibility is decided by role (see <see cref="IsOwnerOnly"/>) and by the profile's own active flag in the queries.
    /// </summary>
    public static bool IsPubliclyVisible(string? name, string? email, string? phone, string? whatsApp) => true;
}
