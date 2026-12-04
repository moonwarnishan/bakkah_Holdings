using System.Text.Json;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services;

namespace BakkahHolding.Tests;

/// <summary>G8 (mail passwords encrypted, never rendered back) and G7 (visible warning when SMTP is not configured).</summary>
public class GapSmtpTests
{
    private sealed class ReversingProtector : ISecretProtector
    {
        public string Protect(string plain) => new string(plain.Reverse().ToArray());
        public string? Unprotect(string? protectedValue) =>
            string.IsNullOrEmpty(protectedValue) ? null : new string(protectedValue.Reverse().ToArray());
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public void Codec_encrypts_with_prefix_and_round_trips()
    {
        var p = new ReversingProtector();
        var stored = MailSecretCodec.Encrypt(p, "s3cret");

        Assert.True(MailSecretCodec.IsEncrypted(stored));
        Assert.DoesNotContain("s3cret", stored);
        Assert.Equal("s3cret", MailSecretCodec.Reveal(p, stored));
    }

    [Fact]
    public void Codec_reads_legacy_plain_text_and_handles_empty_or_missing_protector()
    {
        var p = new ReversingProtector();
        Assert.Equal("legacy", MailSecretCodec.Reveal(p, "legacy"));
        Assert.Null(MailSecretCodec.Reveal(p, null));
        Assert.Null(MailSecretCodec.Reveal(p, ""));
        // Encrypted value but no protector: cannot be used, must not leak the ciphertext as a password.
        Assert.Null(MailSecretCodec.Reveal(null, MailSecretCodec.Prefix + "abc"));
    }

    [Fact]
    public async Task Unconfigured_smtp_logs_a_visible_warning()
    {
        var logger = new CapturingLogger<EmailService>();
        var email = new EmailService(logger, () => Task.FromResult(new SmtpSettings()));

        Assert.False(await email.IsSmtpConfiguredAsync());
        Assert.Null(await email.GetFromEmailAsync());
        Assert.False(await email.SendEmailAsync("a@example.com", "s", "b"));

        Assert.True(logger.Entries.Count(e => e.Level == LogLevel.Warning && e.Message.Contains("SMTP is not configured")) >= 3);
    }

    [Fact]
    public void Smtp_view_never_renders_the_stored_password_and_banner_is_wired()
    {
        var view = File.ReadAllText(TestPaths.WebProject("Areas", "Admin", "Views", "Settings", "Smtp.cshtml"));
        Assert.DoesNotContain("imap.Password", view);
        Assert.Contains("HasPassword", view);
        Assert.Contains("_SmtpWarning", view);

        var dashboard = File.ReadAllText(TestPaths.WebProject("Areas", "Admin", "Views", "Dashboard", "Index.cshtml"));
        Assert.Contains("_SmtpWarning", dashboard);

        var controller = File.ReadAllText(TestPaths.WebProject("Areas", "Admin", "Controllers", "SettingsController.cs"));
        Assert.DoesNotContain("Password = dto.Password", controller);
    }

    [Fact]
    public void Smtp_warning_keys_exist_in_both_languages()
    {
        foreach (var lang in new[] { "en", "bn" })
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(
                File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, "gaps-smtp.json")))!;
            foreach (var key in new[] { "gaps.smtp.warn.title", "gaps.smtp.warn.body", "gaps.smtp.warn.action", "gaps.smtp.password.set" })
                Assert.False(string.IsNullOrWhiteSpace(map.GetValueOrDefault(key)), $"{lang}: {key}");
        }
    }
}
