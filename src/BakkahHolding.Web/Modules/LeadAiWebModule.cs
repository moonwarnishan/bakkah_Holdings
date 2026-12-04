using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Ai;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// LM6 - AI (IAiProvider clients, IAiProviderFactory, IAiTextService)
/// Typed HttpClients (one per protocol) use <see cref="AiHttp.CreateHandler"/>: no redirects, no proxy, private / loopback targets blocked
/// at connect time. Logging handlers are removed so URLs and headers of provider calls never reach the logs. Tests replace the handler with
/// <c>services.AddHttpClient&lt;OpenAiProvider&gt;().ConfigurePrimaryHttpMessageHandler(() => fake)</c> or register their own IAiProvider.
/// Already called from AddWebModules().
/// </summary>
public static class LeadAiWebModule
{
    public static IServiceCollection AddLeadAiModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        AddClient<AnthropicProvider>(services);
        AddClient<OpenAiProvider>(services);
        AddClient<AzureOpenAiProvider>(services);
        AddClient<GeminiProvider>(services);

        services.AddScoped<IAiProviderFactory, AiProviderFactory>();
        services.AddScoped<IAiRunLog, AiRunLog>();
        services.AddScoped<IAiTextService, AiTextService>();
        services.AddSingleton<AiUserThrottle>(_ => new AiUserThrottle(configuration.GetValue("Ai:RequestsPerMinutePerUser", 20), 60));
        return services;
    }

    private static void AddClient<T>(IServiceCollection services) where T : class, IAiProvider
    {
        services.AddHttpClient<T>(client => client.Timeout = Timeout.InfiniteTimeSpan) // the provider enforces TimeoutSeconds itself
            .ConfigurePrimaryHttpMessageHandler(() => AiHttp.CreateHandler())
            .RemoveAllLoggers();
        services.AddTransient<IAiProvider>(sp => sp.GetRequiredService<T>());
    }
}
