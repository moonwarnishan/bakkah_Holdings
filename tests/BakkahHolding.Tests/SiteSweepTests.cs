using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Tests;

/// <summary>
/// Full-site sweep on a throwaway EF InMemory database (never DefaultConnection) with the demo seed: every GET route as six identities,
/// POSTs without an anti-forgery token, IDOR on customer data, hostile form input, and the language / dark-mode pages.
/// </summary>
public class SiteSweepTests : IDisposable
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly ITestOutputHelper _out;
    private readonly BakkahWebFactory _root;
    private readonly WebApplicationFactory<Program> _app;

    static SiteSweepTests() => Environment.SetEnvironmentVariable("Seed__DemoPassword", "Demo-Customer-Pass-123!");

    public SiteSweepTests(ITestOutputHelper output)
    {
        _out = output;
        _root = BakkahWebFactory.WithDemoSeed();
        _app = T4.Open(_root, headerAuth: true);
        T4.SeedAsync(_app).GetAwaiter().GetResult();
    }

    public void Dispose() => _root.Dispose();

    // ------------------------------------------------------------------------------------------ helpers

    private static bool IsRefusal(HttpResponseMessage r) =>
        r.StatusCode == HttpStatusCode.Forbidden
        || (r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
            && (r.Headers.Location?.OriginalString.Contains("access-denied", StringComparison.OrdinalIgnoreCase) ?? false));

    private static bool IsLoginRedirect(HttpResponseMessage r) =>
        r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
        && (r.Headers.Location?.OriginalString.Contains("Login", StringComparison.OrdinalIgnoreCase) ?? false);

    private sealed record Sweep(string Url, string Method, string Name, List<HasPermissionAttribute> Perms, bool Authorized, bool Anonymous, bool IgnoresAntiforgery, bool HasParams, bool TakesArgs = false);

    private static readonly string[] SkipUrlParts = { "/logout", "/health", "/signout", "/impersonat" };

    private Dictionary<string, string> SampleValues()
    {
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["slug"] = db.Properties.IgnoreQueryFilters().Select(p => p.Slug).FirstOrDefault() ?? "x",
            ["categorySlug"] = db.ServiceCategories.IgnoreQueryFilters().Select(c => c.Slug).FirstOrDefault() ?? "x",
            ["itemSlug"] = db.ServiceItems.IgnoreQueryFilters().Select(c => c.Slug).FirstOrDefault() ?? "x",
        };
        return map;
    }

    /// <summary>Every MVC action and Razor page endpoint, as concrete URLs per HTTP method, from the real endpoint data sources.</summary>
    private List<Sweep> Enumerate()
    {
        var samples = SampleValues();
        var result = new Dictionary<string, Sweep>(StringComparer.OrdinalIgnoreCase);
        var sources = _app.Services.GetRequiredService<EndpointDataSource>();
        foreach (var e in sources.Endpoints.OfType<RouteEndpoint>())
        {
            var action = e.Metadata.GetMetadata<ControllerActionDescriptor>();
            var page = e.Metadata.GetMetadata<PageActionDescriptor>();
            if (action == null && page == null) continue;
            if (action != null && action.ControllerTypeInfo.Namespace?.Contains(".Api", StringComparison.Ordinal) == true && false) continue;

            var methods = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? (page != null ? new[] { "GET", "POST" } : new[] { "GET" });
            var pattern = e.RoutePattern;
            var actionParams = action?.Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>();

            foreach (var withId in new[] { false, true })
            {
                var sb = new StringBuilder();
                var hasParams = false;
                var skip = false;
                foreach (var seg in pattern.PathSegments)
                {
                    var part = new StringBuilder();
                    var omit = false;
                    foreach (var p in seg.Parts)
                    {
                        switch (p)
                        {
                            case RoutePatternLiteralPart lit: part.Append(lit.Content); break;
                            case RoutePatternSeparatorPart sep: part.Append(sep.Content); break;
                            case RoutePatternParameterPart par:
                                if (par.IsCatchAll) { omit = true; break; }
                                if (pattern.RequiredValues.TryGetValue(par.Name, out var rv) && rv is string rs && !string.IsNullOrEmpty(rs)) { part.Append(rs); break; }
                                if (par.Default is string ds && !string.IsNullOrEmpty(ds) && par.IsOptional == false && par.Name is "controller" or "action" or "area") { part.Append(ds); break; }
                                if (par.IsOptional)
                                {
                                    if (withId && par.Name.Equals("id", StringComparison.OrdinalIgnoreCase)) { part.Append('1'); hasParams = true; }
                                    else omit = true;
                                    break;
                                }
                                hasParams = true;
                                var constraint = par.ParameterPolicies.FirstOrDefault()?.Content ?? "";
                                if (samples.TryGetValue(par.Name, out var sv)) part.Append(sv);
                                else if (constraint == "int" || par.Name.EndsWith("id", StringComparison.OrdinalIgnoreCase)) part.Append('1');
                                else part.Append("x");
                                break;
                        }
                    }
                    if (omit) { if (seg.Parts.Count == 1) continue; skip = true; break; }
                    sb.Append('/').Append(part);
                }
                if (skip) continue;
                if (withId && !hasParams) continue;
                if (withId && !actionParams.Contains("id")) continue;
                var url = sb.Length == 0 ? "/" : sb.ToString();
                if (SkipUrlParts.Any(s => url.Contains(s, StringComparison.OrdinalIgnoreCase))) continue;

                var perms = e.Metadata.GetOrderedMetadata<HasPermissionAttribute>().ToList();
                var authorize = e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any();
                var anon = e.Metadata.GetMetadata<IAllowAnonymous>() != null;
                var ignoreAf = e.Metadata.GetMetadata<IAntiforgeryMetadata>() is { RequiresValidation: false };
                var name = action != null ? $"{action.ControllerName}.{action.ActionName}" : page!.RelativePath;
                foreach (var m in methods)
                {
                    if (m != "GET" && m != "POST") continue;
                    result[m + " " + url] = new Sweep(url, m, name, perms, authorize, anon, ignoreAf, hasParams, actionParams.Count > 0);
                }
            }
        }
        return result.Values.OrderBy(r => r.Url, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<string> NewUserAsync(string role, string tag, params string[] customPermissions)
    {
        using var scope = _app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var roleName = role;
        if (customPermissions.Length > 0)
        {
            roleName = "Sweep " + tag + " " + Guid.NewGuid().ToString("N")[..6];
            var created = await sp.GetRequiredService<IRolePermissionService>().CreateRoleAsync(roleName, customPermissions);
            Assert.True(created.Success, created.Error);
        }
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"sweep-{tag}-{Guid.NewGuid().ToString("N")[..8]}@example.test";
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "Sweep", LastName = tag, EmailConfirmed = true, IsActive = true };
        var r = await um.CreateAsync(user, "Test-Pass-123!");
        Assert.True(r.Succeeded, string.Join(", ", r.Errors.Select(x => x.Description)));
        Assert.True((await um.AddToRoleAsync(user, roleName)).Succeeded);
        sp.GetRequiredService<IPermissionService>().InvalidateAll();
        return user.Id;
    }

    private async Task<string> SuperAdminIdAsync()
    {
        using var scope = _app.Services.CreateScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await um.FindByEmailAsync(AppConstants.DefaultAdmin.Email);
        Assert.NotNull(admin);
        return admin!.Id;
    }

    private async Task<HashSet<string>> PermsOfAsync(string userId)
    {
        using var scope = _app.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IPermissionService>().GetUserPermissionsAsync(userId)).ToHashSet();
    }

    private static bool Satisfies(Sweep r, HashSet<string> perms) =>
        r.Perms.All(a => a.Permissions.Any(perms.Contains));

    // ------------------------------------------------------------------------------------------ (1)+(2) route sweep

    [Fact]
    public async Task Every_get_route_behaves_for_each_identity()
    {
        var routes = Enumerate();
        var gets = routes.Where(r => r.Method == "GET").ToList();
        Assert.True(gets.Count > 150, "route discovery found only " + gets.Count);
        _out.WriteLine($"Endpoints: {routes.Count} (GET {gets.Count}, POST {routes.Count(r => r.Method == "POST")})");

        var identities = new List<(string Name, string? Id, bool IsAdmin)>
        {
            ("anonymous", null, false),
            ("customer", await NewUserAsync(RoleNames.User, "cust"), false),
            ("agent", await NewUserAsync(RoleNames.Agent, "agent"), false),
            ("provider", await NewUserAsync(RoleNames.ServiceProvider, "prov"), false),
            ("limited", await NewUserAsync("", "lim", Permissions.Faqs.View), false),
            ("superadmin", await SuperAdminIdAsync(), true),
        };

        var failures = new List<string>();
        foreach (var (name, id, isAdmin) in identities)
        {
            var client = T4.Client(_app, id);
            var perms = id == null ? new HashSet<string>() : await PermsOfAsync(id);
            var covered = 0;
            var statuses = new Dictionary<int, int>();
            foreach (var r in gets)
            {
                HttpResponseMessage res;
                try { res = await client.GetAsync(r.Url); }
                catch (Exception ex) { failures.Add($"[{name}] {r.Url} threw {ex.GetType().Name}: {ex.Message}"); continue; }
                using (res)
                {
                    covered++;
                    var code = (int)res.StatusCode;
                    statuses[code] = statuses.GetValueOrDefault(code) + 1;
                    var where = $"[{name}] GET {r.Url} ({r.Name}) -> {code}";
                    if (code >= 500) { failures.Add(where); continue; }

                    var protectedRoute = (r.Authorized || r.Perms.Count > 0) && !r.Anonymous;
                    if (id == null)
                    {
                        if (protectedRoute && !(IsLoginRedirect(res) || res.StatusCode == HttpStatusCode.Unauthorized))
                            failures.Add(where + " (anonymous must be sent to login)");
                        continue;
                    }

                    if (isAdmin)
                    {
                        var stock = r.Name.StartsWith("/Areas/Identity") || r.Url == "/Account/AccessDenied";
                        if (stock) { }
                        else if ((IsRefusal(res) && r.Url != "/access-denied") || IsLoginRedirect(res)) failures.Add(where + " (super admin refused)");
                        else if (res.StatusCode != HttpStatusCode.OK && !r.HasParams && !r.TakesArgs && !r.Url.Equals("/access-denied") && (int)res.StatusCode is < 300 or >= 400)
                            failures.Add(where + " (super admin expected 200)");
                        continue;
                    }

                    if (r.Perms.Count > 0 && !r.Anonymous)
                    {
                        var allowed = Satisfies(r, perms);
                        if (!allowed && !IsRefusal(res)) failures.Add(where + " (expected access denied)");
                        if (allowed && IsRefusal(res)) failures.Add(where + " (allowed by permission but refused)");
                    }
                    else if (r.Authorized && !r.Anonymous && (IsRefusal(res) || IsLoginRedirect(res)))
                    {
                        failures.Add(where + " (signed-in user refused on [Authorize] route)");
                    }
                }
            }
            _out.WriteLine($"{name}: {covered} GET routes; statuses {string.Join(", ", statuses.OrderBy(s => s.Key).Select(s => s.Key + "x" + s.Value))}");
        }
        Assert.True(failures.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, failures.Take(60)) + $"{Environment.NewLine}({failures.Count} total)");
    }

    // ------------------------------------------------------------------------------------------ (3) anti-forgery

    [Fact]
    public async Task Every_post_without_an_antiforgery_token_is_rejected_with_400()
    {
        var posts = Enumerate().Where(r => r.Method == "POST").ToList();
        Assert.True(posts.Count > 50, "POST discovery found only " + posts.Count);
        var admin = T4.Client(_app, await SuperAdminIdAsync());
        var anon = T4.Client(_app);
        var failures = new List<string>();
        var exempt = new List<string>();
        foreach (var r in posts)
        {
            if (r.IgnoresAntiforgery || r.Url.StartsWith("/payments/", StringComparison.OrdinalIgnoreCase) || r.Url.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)) { exempt.Add(r.Url); continue; }
            var client = r.Authorized || r.Perms.Count > 0 ? admin : anon;
            using var res = await client.PostAsync(r.Url, new FormUrlEncodedContent(new Dictionary<string, string>()));
            if (res.StatusCode != HttpStatusCode.BadRequest && res.StatusCode != HttpStatusCode.TooManyRequests) failures.Add($"POST {r.Url} ({r.Name}) -> {(int)res.StatusCode}");
        }
        _out.WriteLine($"POST endpoints: {posts.Count}; exempt (IgnoreAntiforgery): {string.Join(", ", exempt)}");
        Assert.True(failures.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    // ------------------------------------------------------------------------------------------ (4) IDOR

    private static async Task<string> TokenAsync(HttpClient client, string url)
    {
        var html = await (await client.GetAsync(url)).Content.ReadAsStringAsync();
        return Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
    }

    [Fact]
    public async Task A_customer_cannot_read_or_change_another_customers_booking_payment_lease_or_lead()
    {
        var a = await NewUserAsync(RoleNames.User, "idorA");
        var b = await NewUserAsync(RoleNames.User, "idorB");
        int bookingId, paymentId, leaseId, invoiceId, leadId, requestId;
        const string marker = "IDOR-SECRET-MARKER";
        using (var scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var property = new Property { Title = "Idor " + marker, Slug = "idor-" + Guid.NewGuid().ToString("N")[..8], Price = 1_000_000m, IsActive = true, IsVerified = true, Status = PropertyStatus.Available };
            db.Properties.Add(property);
            await db.SaveChangesAsync();

            var booking = new Booking
            {
                ReferenceNo = "BK-IDOR-" + Guid.NewGuid().ToString("N")[..6], PropertyId = property.Id, UserId = b, Status = BookingStatus.Pending,
                PaymentMode = BookingPaymentMode.Full, TotalPrice = property.Price, Currency = "BDT", ContactName = marker, ContactPhone = "01700000001",
                ContactEmail = "idor-b@example.test", ReservedUntil = DateTime.UtcNow.AddHours(24)
            };
            db.Bookings.Add(booking);
            var payment = new Payment
            {
                TranId = "IDOR-" + Guid.NewGuid().ToString("N")[..12], PurposeType = PaymentPurposeType.Deposit, PurposeRefId = 1, UserId = b,
                Amount = 1234m, Currency = "BDT", Status = PaymentStatus.Paid, PaidAt = DateTime.UtcNow
            };
            db.Payments.Add(payment);
            var lease = new Lease
            {
                PropertyId = property.Id, TenantUserId = b, StartDate = DateTime.UtcNow.Date, MonthlyRent = 5000m, SecurityDeposit = 0m, DueDay = 5,
                Status = LeaseStatus.Active, Notes = marker
            };
            var inv = new RentInvoice
            {
                InvoiceNo = "RI-IDOR-" + Guid.NewGuid().ToString("N")[..6], PeriodStart = DateTime.UtcNow.Date, PeriodEnd = DateTime.UtcNow.Date.AddDays(29),
                DueDate = DateTime.UtcNow.Date.AddDays(4), Amount = 5000m, Currency = "BDT", Status = RentInvoiceStatus.Unpaid
            };
            lease.Invoices.Add(inv);
            db.Leases.Add(lease);
            var source = await db.LeadSources.FirstAsync();
            var stage = await db.LeadStages.OrderBy(s => s.Id).FirstAsync();
            var lead = new Lead
            {
                ReferenceNo = "LD-IDOR-" + Guid.NewGuid().ToString("N")[..6], Name = marker, Phone = "01799999999", NormalizedPhone = "8801799999999",
                Email = "idor-lead@example.test", NormalizedEmail = "idor-lead@example.test", OwnerUserId = b, SourceId = source.Id, StageId = stage.Id
            };
            db.Leads.Add(lead);
            await db.SaveChangesAsync();
            bookingId = booking.Id; paymentId = payment.Id; leaseId = lease.Id; invoiceId = inv.Id; leadId = lead.Id;

            var item = await db.ServiceItems.IgnoreQueryFilters().FirstOrDefaultAsync();
            requestId = 0;
            if (item != null)
            {
                var req = new ServiceRequest
                {
                    ReferenceNo = "SR-IDOR-" + Guid.NewGuid().ToString("N")[..6], ServiceItemId = item.Id, UserId = b, ContactName = marker,
                    ContactPhone = "01700000002", Address = "Idor address 12345"
                };
                db.ServiceRequests.Add(req);
                await db.SaveChangesAsync();
                requestId = req.Id;
            }
        }

        var attacker = T4.Client(_app, a);
        var owner = T4.Client(_app, b);
        var urls = new List<string>
        {
            $"/User/Bookings/Details/{bookingId}", $"/User/Payments/Details/{paymentId}", $"/User/Payments/Receipt/{paymentId}",
            $"/User/Leases/Details/{leaseId}", $"/User/RentInvoices/Details/{invoiceId}", $"/User/RentInvoices/Statement/{invoiceId}",
            $"/User/Installments/Details/{bookingId}", $"/Admin/Leads/Details/{leadId}", $"/Admin/Leads/Edit/{leadId}",
            $"/Admin/Bookings/Details/{bookingId}", $"/Admin/Payments/Details/{paymentId}", $"/Admin/Leases/Details/{leaseId}"
        };
        if (requestId > 0) urls.Add($"/User/ServiceRequests/Details/{requestId}");

        var failures = new List<string>();
        foreach (var url in urls)
        {
            using var res = await attacker.GetAsync(url);
            var body = res.StatusCode == HttpStatusCode.OK ? await res.Content.ReadAsStringAsync() : "";
            var ok = res.StatusCode != HttpStatusCode.OK && (int)res.StatusCode < 500;
            if (!ok || body.Contains(marker)) failures.Add($"attacker GET {url} -> {(int)res.StatusCode}");
        }

        // positive control: the owner does reach their own booking and payment
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/User/Bookings/Details/{bookingId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/User/Payments/Details/{paymentId}")).StatusCode);

        // lists never show the other customer's rows
        foreach (var list in new[] { "/User/Bookings", "/User/Payments", "/User/Leases", "/User/RentInvoices", "/User/ServiceRequests" })
        {
            var html = await (await attacker.GetAsync(list)).Content.ReadAsStringAsync();
            if (html.Contains(marker) || html.Contains("1,234")) failures.Add($"attacker list {list} leaks the other customer's data");
        }

        // writes: cancel / pay another customer's records with a valid token of the attacker
        var token = await TokenAsync(attacker, "/User/Bookings");
        if (!string.IsNullOrEmpty(token))
        {
            foreach (var url in new[] { $"/User/Bookings/Cancel/{bookingId}", $"/User/RentInvoices/Pay/{invoiceId}", $"/User/Installments/Pay/{bookingId}" })
            {
                using var res = await attacker.PostAsync(url, new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
                if ((int)res.StatusCode >= 500) failures.Add($"attacker POST {url} -> {(int)res.StatusCode}");
            }
            using var scope = _app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var status = (await db.Bookings.IgnoreQueryFilters().AsNoTracking().FirstAsync(x => x.Id == bookingId)).Status;
            if (status != BookingStatus.Pending) failures.Add("attacker changed the other customer's booking to " + status);
        }
        Assert.True(failures.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    // ------------------------------------------------------------------------------------------ (5) forms

    private static IEnumerable<(string Name, string Text)> Payloads()
    {
        yield return ("empty", "");
        yield return ("long", new string('a', 5000));
        yield return ("bangla", "আমি একটি ফ্ল্যাট কিনতে চাই। ধন্যবাদ।");
        yield return ("special", "O'Brien & \"Sons\" <b>x</b> ; DROP TABLE Leads;-- %00 \\ {{7*7}}");
        yield return ("xss", "<script>alert(1)</script><img src=x onerror=alert(2)>");
    }

    private static string Phone(int n) => "01713" + (200000 + n).ToString("D6");

    [Fact]
    public async Task Public_forms_survive_hostile_input_and_escape_it()
    {
        var client = T4.Client(_app);
        var admin = T4.Client(_app, await SuperAdminIdAsync());
        var failures = new List<string>();
        var token = await TokenAsync(client, "/Contact");
        Assert.False(string.IsNullOrEmpty(token));
        var n = 0;
        foreach (var (name, text) in Payloads())
        {
            n++;
            // lead capture
            var f = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token, ["Name"] = name == "long" ? "Rahim" : "Rahim " + text.Replace("\n", " "), ["Phone"] = Phone(n),
                ["Email"] = $"sweep{n}@example.com", ["Message"] = text, ["Consent"] = "true"
            };
            foreach (var endpoint in new[] { "/LeadCapture/Contact", "/LeadCapture/Property", "/LeadCapture/Service" })
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new FormUrlEncodedContent(f) };
                req.Headers.Add("X-Requested-With", "XMLHttpRequest");
                using var res = await client.SendAsync(req);
                if ((int)res.StatusCode >= 500) failures.Add($"{endpoint} [{name}] -> {(int)res.StatusCode}");
                var body = await res.Content.ReadAsStringAsync();
                if (body.Contains("<script>alert(1)", StringComparison.Ordinal)) failures.Add($"{endpoint} [{name}] reflects raw script");
            }

            // contact form (ajax + classic)
            var c = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token, ["Name"] = name == "long" ? "Rahim" : "Rahim " + text.Replace("\n", " "), ["Email"] = $"contact{n}@example.com",
                ["Phone"] = Phone(n + 50), ["Subject"] = name == "long" ? "Hello" : "Hello " + text, ["Message"] = text, ["Consent"] = "true"
            };
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/Contact/SendAjax") { Content = new FormUrlEncodedContent(c) })
            {
                req.Headers.Add("X-Requested-With", "XMLHttpRequest");
                using var res = await client.SendAsync(req);
                if ((int)res.StatusCode >= 500) failures.Add($"/Contact/SendAjax [{name}] -> {(int)res.StatusCode}");
                var body = await res.Content.ReadAsStringAsync();
                if (body.Contains("<script>alert(1)", StringComparison.Ordinal)) failures.Add($"/Contact/SendAjax [{name}] reflects raw script");
            }
            using (var res = await client.PostAsync("/Contact", new FormUrlEncodedContent(c)))
            {
                if ((int)res.StatusCode >= 500) failures.Add($"POST /Contact [{name}] -> {(int)res.StatusCode}");
                var body = await res.Content.ReadAsStringAsync();
                if (body.Contains("<script>alert(1)", StringComparison.Ordinal)) failures.Add($"POST /Contact [{name}] reflects raw script");
            }
        }

        // hostile data stored above must be escaped wherever staff read it
        foreach (var page in new[] { "/Admin/Leads", "/Admin/Contacts", "/Admin/Leads/Details/1", "/Admin/Contacts/Details/1", "/Admin/LeadBoard" })
        {
            using var res = await admin.GetAsync(page);
            if ((int)res.StatusCode >= 500) failures.Add($"admin {page} -> {(int)res.StatusCode}");
            var body = await res.Content.ReadAsStringAsync();
            if (body.Contains("<script>alert(1)", StringComparison.Ordinal) || body.Contains("onerror=alert(2)>", StringComparison.Ordinal) && !body.Contains("&lt;img"))
                failures.Add($"admin {page} renders the XSS payload unescaped");
        }
        var leadIds = await LeadIdsAsync();
        foreach (var id in leadIds.Take(8))
        {
            var body = await (await admin.GetAsync($"/Admin/Leads/Details/{id}")).Content.ReadAsStringAsync();
            if (body.Contains("<script>alert(1)", StringComparison.Ordinal)) failures.Add($"lead {id} details renders raw script");
        }
        Assert.True(failures.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    private async Task<List<int>> LeadIdsAsync()
    {
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Leads.IgnoreQueryFilters().Select(l => l.Id).ToListAsync();
    }

    [Fact]
    public async Task A_service_request_form_survives_hostile_input()
    {
        int itemId;
        using (var scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            itemId = await db.ServiceItems.Where(i => i.IsActive).Select(i => i.Id).FirstAsync();
        }
        var customer = await NewUserAsync(RoleNames.User, "svc");
        var client = T4.Client(_app, customer);
        var failures = new List<string>();
        var n = 0;
        foreach (var (name, text) in Payloads())
        {
            n++;
            var token = await TokenAsync(client, $"/services/request/{itemId}");
            if (string.IsNullOrEmpty(token)) { failures.Add("no token on the service request page"); break; }
            var f = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token, ["ContactName"] = name == "empty" ? "" : "Karim " + (text.Length > 50 ? "x" : text),
                ["ContactPhone"] = name == "empty" ? "" : "0171320" + (1000 + n), ["ContactEmail"] = $"svc{n}@example.com",
                ["Address"] = name == "empty" ? "" : "House 12, Road 5, Dhaka", ["Notes"] = text
            };
            using var res = await client.PostAsync($"/services/request/{itemId}", new FormUrlEncodedContent(f));
            var body = await res.Content.ReadAsStringAsync();
            if ((int)res.StatusCode >= 500) failures.Add($"service request [{name}] -> {(int)res.StatusCode}");
            if (body.Contains("<script>alert(1)", StringComparison.Ordinal)) failures.Add($"service request [{name}] reflects raw script");
            if (name == "empty" && res.StatusCode != HttpStatusCode.OK) failures.Add("empty service request must re-render the form, got " + (int)res.StatusCode);
        }
        Assert.True(failures.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task Duplicate_lead_submissions_merge_into_one_open_lead()
    {
        var client = T4.Client(_app);
        var token = await TokenAsync(client, "/Contact");
        var phone = Phone(777);
        var key = BakkahHolding.Application.Services.Leads.LeadNormalizer.NormalizePhone(phone);
        for (var i = 0; i < 3; i++)
        {
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token, ["Name"] = "Dup Person", ["Phone"] = i == 1 ? "+88" + phone : phone,
                ["Message"] = "message " + i, ["Consent"] = "true"
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, i == 2 ? "/LeadCapture/Property" : "/LeadCapture/Contact") { Content = new FormUrlEncodedContent(form) };
            req.Headers.Add("X-Requested-With", "XMLHttpRequest");
            using var res = await client.SendAsync(req);
            Assert.True((int)res.StatusCode < 500, "submission " + i + " -> " + (int)res.StatusCode);
        }
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var leads = await db.Leads.IgnoreQueryFilters().AsNoTracking().Where(l => l.NormalizedPhone == key).ToListAsync();
        Assert.Single(leads);
    }

    // ------------------------------------------------------------------------------------------ (6) language and theme

    [Theory]
    [InlineData("en", "light")]
    [InlineData("bn", "light")]
    [InlineData("en", "dark")]
    [InlineData("bn", "dark")]
    public async Task Public_pages_render_in_each_language_and_theme(string culture, string theme)
    {
        var client = T4.Client(_app, culture: culture, theme: theme);
        var failures = new List<string>();
        foreach (var url in T4.PublicPages.Concat(new[] { "/Contact", "/FAQ", "/Blog", "/Property" }).Distinct())
        {
            using var res = await client.GetAsync(url);
            var html = await res.Content.ReadAsStringAsync();
            if (res.StatusCode != HttpStatusCode.OK) { failures.Add($"{url} -> {(int)res.StatusCode}"); continue; }
            if (!html.Contains($"lang=\"{culture}\"")) failures.Add($"{url}: html lang is not {culture}");
            if (!html.Contains($"data-theme=\"{theme}\"")) failures.Add($"{url}: data-theme is not {theme}");
            if (culture == "bn" && !Regex.IsMatch(html, "[ঀ-৿]")) failures.Add($"{url}: no Bangla text");
        }
        Assert.True(failures.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, failures));
    }
}
