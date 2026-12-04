using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// LM4 - Communication and assignment (ILeadVisibility, ILeadAssignmentService, ILeadCommunicationService)
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from AddWebModules(); only edit the body of this method.
/// </summary>
public static class LeadCommWebModule
{
    public static IServiceCollection AddLeadCommModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // LM4: register services here.
        return services;
    }
}
