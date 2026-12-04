using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>T4: gateway callbacks accept POST without an antiforgery token; theme variables from settings reach the HTML.</summary>
public class T4PaymentCallbackTests : IClassFixture<BakkahWebFactory>
{
    private readonly WebApplicationFactory<Program> _app;

    public T4PaymentCallbackTests(BakkahWebFactory factory)
    {
        _app = T4.Open(factory, headerAuth: false);
        T4.SeedAsync(_app).GetAwaiter().GetResult();
    }

    private static FormUrlEncodedContent Form(string tranId) => new(new Dictionary<string, string>
    {
        ["tran_id"] = tranId,
        ["status"] = "FAILED",
        ["val_id"] = "t4-val-id",
        ["amount"] = "100.00",
        ["currency"] = "BDT",
        ["value_a"] = "0"
    });

    [Theory]
    [InlineData("/payments/sslcommerz/success")]
    [InlineData("/payments/sslcommerz/fail")]
    [InlineData("/payments/sslcommerz/cancel")]
    [InlineData("/payments/success")]
    [InlineData("/payments/fail")]
    [InlineData("/payments/cancel")]
    public async Task Browser_callbacks_accept_a_post_without_an_antiforgery_token(string url)
    {
        var client = T4.Client(_app);
        var response = await client.PostAsync(url, Form("T4-UNKNOWN-TRAN-1"));

        Assert.NotEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True((int)response.StatusCode < 500, $"{url} returned {(int)response.StatusCode}");
        // The browser is always sent on to a page, never shown a raw error.
        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.OK, $"{url} returned {(int)response.StatusCode}");
    }

    [Theory]
    [InlineData("/payments/sslcommerz/ipn")]
    [InlineData("/payments/ipn")]
    public async Task The_ipn_endpoint_accepts_a_server_post_without_a_token_and_never_errors(string url)
    {
        var response = await T4.Client(_app).PostAsync(url, Form("T4-UNKNOWN-TRAN-2"));

        Assert.NotEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True((int)response.StatusCode < 500, $"{url} returned {(int)response.StatusCode}");
    }

    [Fact]
    public async Task A_callback_without_a_transaction_id_is_ignored_safely()
    {
        var client = T4.Client(_app);
        var response = await client.PostAsync("/payments/sslcommerz/success", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.True((int)response.StatusCode < 500);
        Assert.NotEqual(HttpStatusCode.BadRequest, response.StatusCode);

        var ipn = await client.PostAsync("/payments/sslcommerz/ipn", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.True((int)ipn.StatusCode < 500);
    }

    [Fact]
    public async Task A_callback_with_a_malformed_transaction_id_is_rejected_without_a_server_error()
    {
        var client = T4.Client(_app);
        foreach (var bad in new[] { "'; DROP TABLE Payments;--", new string('A', 500), "<script>alert(1)</script>" })
        {
            var response = await client.PostAsync("/payments/sslcommerz/success", Form(bad));
            Assert.True((int)response.StatusCode < 500, $"tran_id '{bad[..Math.Min(20, bad.Length)]}' returned {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task The_payment_result_page_is_not_available_to_anonymous_visitors_for_someone_elses_payment()
    {
        // The result page is owner-only: an anonymous visitor must never see 200 for an arbitrary transaction.
        var response = await T4.Client(_app).GetAsync("/payments/result/T4-UNKNOWN-TRAN-3");
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.True((int)response.StatusCode < 500);
    }
}

public class T4ThemeSettingsTests : IClassFixture<BakkahWebFactory>
{
    private readonly WebApplicationFactory<Program> _app;

    public T4ThemeSettingsTests(BakkahWebFactory factory)
    {
        _app = T4.Open(factory, headerAuth: false);
        T4.SeedAsync(_app).GetAwaiter().GetResult();
    }

    private async Task SaveAsync(params (string Key, string? Value)[] values)
    {
        using var scope = _app.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await settings.SaveAsync(values.ToDictionary(v => v.Key, v => v.Value));
    }

    [Fact]
    public async Task Default_theme_variables_are_rendered_in_a_nonce_style_element()
    {
        var html = await (await T4.Client(_app).GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("id=\"bk-theme-vars\"", html);
        Assert.Contains("nonce=\"", html);
        Assert.Contains("[data-theme=\"dark\"]{", html);
        // other tests of this class change the stored primary colour, so only the presence of the variable is asserted
        Assert.Contains("--primary:", html);
        Assert.Contains("--primary-dark:", html);
    }

    [Fact]
    public async Task Light_and_dark_overrides_from_settings_are_rendered_as_css_variables()
    {
        await SaveAsync(
            (SettingKeys.Theme.Light("primary"), "#0A1B2C"),
            (SettingKeys.Theme.Dark("primary"), "#C3B2A1"));

        var html = await (await T4.Client(_app).GetAsync("/")).Content.ReadAsStringAsync();
        var style = T4.Between(html, "<style id=\"bk-theme-vars\"", "</style>");

        Assert.Contains("--primary:#0A1B2C;", style, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--primary:#C3B2A1;", style, StringComparison.OrdinalIgnoreCase);
        // light value sits in :root, dark value in the dark block
        Assert.True(style.IndexOf(":root{", StringComparison.Ordinal) < style.IndexOf("--primary:#0A1B2C;", StringComparison.OrdinalIgnoreCase));
        Assert.True(style.IndexOf("[data-theme=\"dark\"]{", StringComparison.Ordinal) < style.IndexOf("--primary:#C3B2A1;", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task An_unsafe_theme_value_can_never_inject_css()
    {
        try
        {
            await SaveAsync((SettingKeys.Theme.Light("ink"), "red;}body{display:none}x{"));
        }
        catch (Exception)
        {
            // Rejecting the value outright is also acceptable; the page must simply never contain it.
        }

        var html = await (await T4.Client(_app).GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("display:none}x{", html);
        Assert.DoesNotContain("red;}body{", html);
    }

    [Fact]
    public void ThemeStyle_builds_variables_for_every_token_in_both_modes_and_ignores_unsafe_values()
    {
        var theme = new ThemeSettings(
            new Dictionary<string, string> { ["primary"] = "#112233" },
            new Dictionary<string, string> { ["primary"] = "expression(alert(1))" },
            "Poppins, sans-serif");

        var css = BakkahHolding.Web.ViewComponents.ThemeStyleViewComponent.BuildCss(theme);

        Assert.Contains(":root{", css);
        Assert.Contains("--primary:#112233;", css);
        Assert.DoesNotContain("expression(", css);
        foreach (var token in ThemeTokens.All)
            Assert.True(css.Split(token.CssVar + ":").Length - 1 >= 2, token.CssVar);
    }
}
