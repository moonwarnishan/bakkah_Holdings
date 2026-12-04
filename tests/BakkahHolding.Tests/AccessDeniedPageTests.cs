using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>Signs a request in as the user named in the X-Test-User header (tests only).</summary>
public sealed class HeaderAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string Scheme = "TestHeader";

    public HeaderAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-User", out var user) || string.IsNullOrWhiteSpace(user))
            return Task.FromResult(AuthenticateResult.NoResult());

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.ToString()),
            new Claim(ClaimTypes.Name, user.ToString()),
            new Claim(ClaimTypes.Role, "User"),
        }, Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
    }
}

public class AccessDeniedPageTests : IClassFixture<BakkahWebFactory>
{
    private readonly WebApplicationFactory<Program> _factory;

    public AccessDeniedPageTests(BakkahWebFactory factory)
    {
        factory.SeedAsync().GetAwaiter().GetResult();
        _factory = factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddAuthentication(HeaderAuthHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>(HeaderAuthHandler.Scheme, _ => { })));
    }

    private HttpClient SignedInClient()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Test-User", "customer-1");
        return client;
    }

    [Fact]
    public async Task Signed_in_user_sees_branded_403_never_404()
    {
        var response = await SignedInClient().GetAsync("/access-denied");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("You do not have permission to visit this page", body);
        Assert.Contains("403", body);
    }

    [Fact]
    public async Task Access_denied_page_is_bangla_when_the_culture_cookie_says_so()
    {
        var client = SignedInClient();
        client.DefaultRequestHeaders.Add("Cookie", ".AspNetCore.Culture=c%3Dbn%7Cuic%3Dbn");
        var response = await client.GetAsync("/access-denied");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("এই পৃষ্ঠাটি দেখার অনুমতি আপনার নেই", body);
    }

    [Fact]
    public async Task Design_system_assets_are_served()
    {
        var client = _factory.CreateClient();
        var css = await client.GetAsync("/css/bakkah.css");
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Contains("text/css", css.Content.Headers.ContentType!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/js/bakkah.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/css/bakkah-fonts.css")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/images/brand/bakkah-logo-light.svg")).StatusCode);
    }
}
