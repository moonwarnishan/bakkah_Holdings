using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Localization;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Localization;
using BakkahHolding.Web.Middleware;
using BakkahHolding.Web.Modules;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Startup;

/// <summary>FOUNDATION-OWNED wiring: permissions, localization, theme, module registration.</summary>
public static class FoundationServiceExtensions
{
    public const string AccessDeniedPath = "/access-denied";

    public static IServiceCollection AddFoundationWebServices(this IServiceCollection services, IConfiguration configuration)
    {
        // ---- Permission system
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        services.AddScoped<IViewPermission, ViewPermission>();

        // Razor HTML-encodes non-ASCII by default, which turns every Bangla letter (and the taka sign) into a numeric entity.
        // Allow the scripts the site uses so markup stays readable and small; encoding of markup characters is unchanged.
        services.Configure<Microsoft.Extensions.WebEncoders.WebEncoderOptions>(o =>
            o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement, UnicodeRanges.LatinExtendedA,
                UnicodeRanges.Bengali, UnicodeRanges.GeneralPunctuation, UnicodeRanges.CurrencySymbols));

        // ---- Localization (cookie culture + JSON files)
        services.AddSingleton<LocalizationStore>();
        services.AddScoped<ILocalizer, RequestLocalizer>();
        services.Configure<RequestLocalizationOptions>(options =>
        {
            var cultures = LocalizationStore.SupportedCultures.Select(c => new CultureInfo(c)).ToList();
            options.DefaultRequestCulture = new RequestCulture("en");
            options.SupportedCultures = cultures;
            options.SupportedUICultures = cultures;
            options.ApplyCurrentCultureToResponseHeaders = true;

            // Order: the visitor's cookie, then the admin-configured default language. Accept-Language is
            // deliberately not used so the configured default is predictable.
            options.RequestCultureProviders.Clear();
            options.RequestCultureProviders.Add(new CookieRequestCultureProvider());
            options.RequestCultureProviders.Add(new CustomRequestCultureProvider(async ctx =>
            {
                var site = ctx.RequestServices.GetService<ISiteSettings>();
                if (site == null) return null;
                var model = await site.GetAsync(ctx.RequestAborted);
                return new ProviderCultureResult(model.Localization.DefaultLanguage);
            }));
        });

        // ---- Module registrations (Web layer)
        services.AddWebModules(configuration);

        return services;
    }

    /// <summary>Call after UseRouting and before UseAuthentication.</summary>
    public static IApplicationBuilder UseFoundationLocalization(this IApplicationBuilder app) =>
        app.UseRequestLocalization();

    /// <summary>Call after UseAuthentication.</summary>
    public static IApplicationBuilder UseSiteContext(this IApplicationBuilder app) =>
        app.UseMiddleware<SiteContextMiddleware>();
}
