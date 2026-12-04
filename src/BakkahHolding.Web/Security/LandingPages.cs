using BakkahHolding.Domain.Constants;

namespace BakkahHolding.Web.Security;

/// <summary>
/// Decides where a signed-in user lands, from permissions instead of role names (module M4), so custom roles such as
/// an accountant get the back-office dashboard and a customer gets the account area.
/// </summary>
public static class LandingPages
{
    public static string For(IReadOnlySet<string> permissions)
    {
        if (permissions.Contains(Permissions.Dashboard.View)) return AppConstants.Routes.AdminDashboard;
        if (permissions.Contains(Permissions.Agent.Dashboard)) return AppConstants.Routes.AgentDashboard;
        if (permissions.Contains(Permissions.Customer.Dashboard)) return AppConstants.Routes.UserDashboard;
        return AppConstants.Routes.Home;
    }

    /// <summary>The "create listing" page this user should use (back-office, agent or customer).</summary>
    public static string CreateListing(IReadOnlySet<string> permissions)
    {
        if (permissions.Contains(Permissions.Properties.Create)) return "/Admin/Properties/Create";
        if (permissions.Contains(Permissions.Agent.Properties)) return "/Agent/Properties/Create";
        return "/User/Properties/Create";
    }
}
