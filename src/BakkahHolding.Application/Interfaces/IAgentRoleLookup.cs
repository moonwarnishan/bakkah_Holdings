namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// E-mail addresses of accounts that hold the Agent role. Used to tell a real agent apart from a
/// "Property Owner" profile (auto-created when an ordinary user lists a property): a profile that
/// still carries the owner bio is shown publicly as soon as its account is made an Agent.
/// Implemented in Infrastructure because the Identity tables are not visible to Application.
/// </summary>
public interface IAgentRoleLookup
{
    Task<HashSet<string>> GetAgentRoleEmailsAsync();
}
