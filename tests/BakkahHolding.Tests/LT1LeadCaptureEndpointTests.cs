using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Controllers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels;

namespace BakkahHolding.Tests;

/// <summary>
/// LT1: the public lead capture endpoints (/LeadCapture/*). Anonymous by design, so every action must carry antiforgery, the public form
/// rate limit, a honeypot and the server-side consent rule - and a duplicate must look exactly like a new lead to the visitor.
/// </summary>
public class LT1LeadCaptureEndpointTests
{
    // ------------------------------------------------------------------ static contract

    private static IEnumerable<MethodInfo> Actions() =>
        typeof(LeadCaptureController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => typeof(Task<IActionResult>).IsAssignableFrom(m.ReturnType) || typeof(IActionResult).IsAssignableFrom(m.ReturnType));

    [Fact]
    public void Every_public_capture_post_is_anonymous_antiforgery_protected_and_rate_limited()
    {
        Assert.NotNull(typeof(LeadCaptureController).GetCustomAttribute<AllowAnonymousAttribute>());

        var posts = Actions().Where(m => m.GetCustomAttribute<HttpPostAttribute>() != null).ToList();
        var names = posts.Select(m => m.Name).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "BookingStart", "Contact", "Newsletter", "Project", "Property", "Service" }, names);

        foreach (var m in posts)
        {
            Assert.True(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() != null, m.Name + " has no antiforgery validation");
            var limit = m.GetCustomAttribute<EnableRateLimitingAttribute>();
            Assert.True(limit != null, m.Name + " has no rate limit");
            Assert.Equal(RateLimitingSetup.PublicFormPolicy, limit!.PolicyName);
        }

        // the only GET is the thank-you page
        Assert.Equal(new[] { "Thanks" }, Actions().Where(m => m.GetCustomAttribute<HttpGetAttribute>() != null).Select(m => m.Name).ToArray());
    }

    [Fact]
    public void The_post_model_has_a_honeypot_and_no_field_that_lets_the_visitor_choose_source_stage_owner_or_score()
    {
        var props = typeof(LeadCaptureForm).GetProperties().Select(p => p.Name).ToHashSet();
        Assert.Contains("Website", props);                       // honeypot
        Assert.Contains("Consent", props);
        foreach (var forbidden in new[] { "SourceCode", "Source", "SourceId", "FormKey", "StageId", "OwnerUserId", "Owner", "AssignedTo", "Score", "Temperature", "TeamId", "UserId", "IsClosed" })
            Assert.DoesNotContain(forbidden, props);
    }

    // ------------------------------------------------------------------ over HTTP

    private static async Task<(BakkahWebFactory Root, WebApplicationFactory<Program> App)> StartAsync(bool globalLimiterOff = true)
    {
        var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = globalLimiterOff ? root.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Enabled", "false")) : root.WithWebHostBuilder(_ => { });
        return (root, app);
    }

    private static async Task<(HttpClient Client, string Token)> ClientWithTokenAsync(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = await (await client.GetAsync("/Contact")).Content.ReadAsStringAsync();
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token), "the contact page must carry an antiforgery token");
        return (client, token);
    }

    private sealed record Reply(HttpStatusCode Status, bool? Success, string? Message, string Body);

    private static async Task<Reply> PostAsync(HttpClient client, string url, Dictionary<string, string> fields, bool ajax = true)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
        if (ajax) req.Headers.Add("X-Requested-With", "XMLHttpRequest");
        using var res = await client.SendAsync(req);
        var body = await res.Content.ReadAsStringAsync();
        bool? ok = null;
        string? msg = null;
        if (res.Content.Headers.ContentType?.MediaType == "application/json")
        {
            using var doc = JsonDocument.Parse(body);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(p.Name, "success", StringComparison.OrdinalIgnoreCase)) ok = p.Value.GetBoolean();
                if (string.Equals(p.Name, "message", StringComparison.OrdinalIgnoreCase)) msg = p.Value.GetString();
            }
        }
        return new Reply(res.StatusCode, ok, msg, body);
    }

    private static Dictionary<string, string> Form(string token, string phone, string? email = null, bool consent = true, string name = "Rahim",
        string message = "I want to see the flat", string? honeypot = null)
    {
        var f = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Name"] = name,
            ["Phone"] = phone,
            ["Message"] = message
        };
        if (email != null) f["Email"] = email;
        if (consent) f["Consent"] = "true";
        if (honeypot != null) f["Website"] = honeypot;
        return f;
    }

    private static async Task<List<Lead>> LeadsAsync(WebApplicationFactory<Program> app, string phone)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var key = LeadNormalizer.NormalizePhone(phone);
        return await db.Leads.IgnoreQueryFilters().AsNoTracking().Where(l => l.NormalizedPhone == key).ToListAsync();
    }

    [Fact]
    public async Task A_post_creates_one_lead_with_consent_a_second_post_is_merged_silently_and_looks_the_same_to_the_visitor()
    {
        var (root, app) = await StartAsync();
        using (root)
        {
            var (client, token) = await ClientWithTokenAsync(app);
            var phone = LT1Fixture.NewLocalPhone();

            var first = await PostAsync(client, "/LeadCapture/Contact", Form(token, phone, message: "first message"));
            Assert.Equal(HttpStatusCode.OK, first.Status);
            Assert.True(first.Success, first.Body);

            var lead = Assert.Single(await LeadsAsync(app, phone));
            Assert.Equal("first message", lead.Message);
            Assert.True(lead.ConsentGiven);
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var source = await db.LeadSources.Where(s => s.Id == lead.SourceId).Select(s => s.Code).SingleAsync();
                Assert.Equal(LeadSourceCodes.WebsiteContact, source);
                Assert.Equal("contact", lead.FormKey);
                var settings = await scope.ServiceProvider.GetRequiredService<ILeadSettingsService>().GetAsync();
                var consent = await db.LeadConsents.SingleAsync(c => c.LeadId == lead.Id && c.Purpose == LeadConsentPurpose.Contact);
                Assert.Equal(settings.ConsentTextEn, consent.ConsentText);
                Assert.Equal(settings.ConsentVersion, consent.TextVersion);
                Assert.Equal("contact", consent.FormKey);
            }

            // same person, other notation, other form: still one lead, and the visitor cannot tell
            var second = await PostAsync(client, "/LeadCapture/Property", Form(token, "+88" + phone, message: "second message"));
            Assert.Equal(first.Status, second.Status);
            Assert.True(second.Success, second.Body);
            Assert.Equal(first.Message, second.Message);

            var after = Assert.Single(await LeadsAsync(app, phone));
            Assert.Equal(lead.Id, after.Id);
            Assert.Equal(1, after.DuplicateCount);
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Assert.Equal(2, await db.LeadSourceHistories.CountAsync(h => h.LeadId == lead.Id));
                Assert.Contains(await db.LeadActivities.Where(a => a.LeadId == lead.Id).ToListAsync(),
                    a => a.Type == LeadActivityType.DuplicateMerged && a.Body == "second message");
            }
        }
    }

    [Fact]
    public async Task The_honeypot_answers_success_but_stores_nothing_and_a_missing_consent_stores_nothing()
    {
        var (root, app) = await StartAsync();
        using (root)
        {
            var (client, token) = await ClientWithTokenAsync(app);
            var phone = LT1Fixture.NewLocalPhone();

            var bot = await PostAsync(client, "/LeadCapture/Contact", Form(token, phone, honeypot: "http://spam.example"));
            Assert.Equal(HttpStatusCode.OK, bot.Status);
            Assert.True(bot.Success);                                 // the bot learns nothing
            Assert.Empty(await LeadsAsync(app, phone));

            var noConsent = await PostAsync(client, "/LeadCapture/Contact", Form(token, phone, consent: false));
            Assert.Equal(HttpStatusCode.OK, noConsent.Status);
            Assert.False(noConsent.Success);
            Assert.False(string.IsNullOrWhiteSpace(noConsent.Message));
            Assert.Empty(await LeadsAsync(app, phone));
        }
    }

    [Fact]
    public async Task Invalid_posts_are_refused_with_a_message_and_store_nothing()
    {
        var (root, app) = await StartAsync();
        using (root)
        {
            var (client, token) = await ClientWithTokenAsync(app);

            // neither phone nor email
            var none = await PostAsync(client, "/LeadCapture/Contact", Form(token, phone: ""));
            Assert.False(none.Success);

            // unusable phone
            var badPhone = await PostAsync(client, "/LeadCapture/Contact", Form(token, phone: "abc"));
            Assert.False(badPhone.Success);

            // unusable email
            var badEmail = await PostAsync(client, "/LeadCapture/Contact", Form(token, phone: "", email: "not-an-email"));
            Assert.False(badEmail.Success);

            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Leads.IgnoreQueryFilters().AnyAsync(l => l.Name == "Rahim"));
        }
    }

    [Fact]
    public async Task The_source_comes_from_the_endpoint_never_from_the_post()
    {
        var (root, app) = await StartAsync();
        using (root)
        {
            var (client, token) = await ClientWithTokenAsync(app);
            var phone = LT1Fixture.NewLocalPhone();
            var fields = Form(token, phone);
            fields["SourceCode"] = LeadSourceCodes.Referral;
            fields["SourceId"] = "1";
            fields["StageId"] = "6";
            fields["OwnerUserId"] = "attacker";
            fields["Score"] = "100";
            Assert.True((await PostAsync(client, "/LeadCapture/Newsletter", fields)).Success);

            var lead = Assert.Single(await LeadsAsync(app, phone));
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(LeadSourceCodes.Newsletter, await db.LeadSources.Where(s => s.Id == lead.SourceId).Select(s => s.Code).SingleAsync());
            Assert.Equal(LeadStageCodes.New, await db.LeadStages.Where(s => s.Id == lead.StageId).Select(s => s.Code).SingleAsync());
            Assert.NotEqual("attacker", lead.OwnerUserId);
            Assert.True(lead.Score < 100);
        }
    }

    [Fact]
    public async Task A_post_without_the_antiforgery_token_is_rejected_and_stores_nothing()
    {
        var (root, app) = await StartAsync();
        using (root)
        {
            var (client, token) = await ClientWithTokenAsync(app);
            var phone = LT1Fixture.NewLocalPhone();
            var fields = Form(token, phone);
            fields.Remove("__RequestVerificationToken");

            var res = await PostAsync(client, "/LeadCapture/Contact", fields, ajax: false);
            Assert.Equal(HttpStatusCode.BadRequest, res.Status);
            Assert.Empty(await LeadsAsync(app, phone));

            // a token from another session is no better
            var other = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var foreign = await PostAsync(other, "/LeadCapture/Contact", Form(token, phone), ajax: false);
            Assert.Equal(HttpStatusCode.BadRequest, foreign.Status);
            Assert.Empty(await LeadsAsync(app, phone));
        }
    }

    [Fact]
    public async Task A_normal_browser_post_redirects_to_the_same_thank_you_page_for_new_and_duplicate()
    {
        var (root, app) = await StartAsync();
        using (root)
        {
            var (client, token) = await ClientWithTokenAsync(app);
            var phone = LT1Fixture.NewLocalPhone();

            var a = await PostAsync(client, "/LeadCapture/Contact", Form(token, phone), ajax: false);
            var b = await PostAsync(client, "/LeadCapture/Contact", Form(token, phone), ajax: false);
            Assert.Equal(HttpStatusCode.Redirect, a.Status);
            Assert.Equal(HttpStatusCode.Redirect, b.Status);

            using var req1 = new HttpRequestMessage(HttpMethod.Post, "/LeadCapture/Contact") { Content = new FormUrlEncodedContent(Form(token, LT1Fixture.NewLocalPhone())) };
            using var res1 = await client.SendAsync(req1);
            using var req2 = new HttpRequestMessage(HttpMethod.Post, "/LeadCapture/Contact") { Content = new FormUrlEncodedContent(Form(token, phone)) };
            using var res2 = await client.SendAsync(req2);
            Assert.Equal(res1.Headers.Location?.ToString(), res2.Headers.Location?.ToString());
            Assert.Single(await LeadsAsync(app, phone));
        }
    }

    [Fact]
    public async Task A_return_url_pointing_to_another_site_is_never_followed()
    {
        var (root, app) = await StartAsync();
        using (root)
        {
            var (client, token) = await ClientWithTokenAsync(app);
            var fields = Form(token, LT1Fixture.NewLocalPhone());
            fields["ReturnUrl"] = "https://evil.example/phish";
            var res = await PostAsync(client, "/LeadCapture/Contact", fields, ajax: false);
            Assert.Equal(HttpStatusCode.Redirect, res.Status);

            using var req = new HttpRequestMessage(HttpMethod.Post, "/LeadCapture/Contact")
            {
                Content = new FormUrlEncodedContent(Form(token, LT1Fixture.NewLocalPhone()).Concat(new[] { new KeyValuePair<string, string>("ReturnUrl", "https://evil.example/phish") }))
            };
            using var raw = await client.SendAsync(req);
            var location = raw.Headers.Location?.ToString() ?? string.Empty;
            Assert.DoesNotContain("evil.example", location);
        }
    }

    [Fact]
    public async Task The_public_form_rate_limit_stops_a_flood_from_one_address()
    {
        var (root, app) = await StartAsync(globalLimiterOff: true);   // the named per-endpoint policy must still apply
        using (root)
        {
            var (client, token) = await ClientWithTokenAsync(app);
            var statuses = new List<HttpStatusCode>();
            for (var i = 0; i < 12; i++)
            {
                var r = await PostAsync(client, "/LeadCapture/Contact", Form(token, LT1Fixture.NewLocalPhone(), honeypot: "bot"));
                statuses.Add(r.Status);
            }

            Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
            Assert.True(statuses.Count(s => s == HttpStatusCode.OK) <= 10, "the limit must engage before the flood is over");
            Assert.Equal(HttpStatusCode.OK, statuses[0]);
        }
    }
}
