using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Controllers;

namespace BakkahHolding.Tests;

/// <summary>
/// Release-gate static checks: localization parity and completeness, no hard-coded colors in views, per-action
/// authorization by reflection (including the abstract booking base), no stale runtime logs, no branding in migrations.
/// </summary>
public class GapCloserTests
{
    // ----- helpers -----------------------------------------------------------------------------------------

    private static Dictionary<string, string> LoadI18n(string lang, string file) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, file)))!;

    private static IEnumerable<string> I18nFiles() =>
        Directory.EnumerateFiles(TestPaths.WebProject("Resources", "i18n", "en"), "*.json").Select(Path.GetFileName)!;

    private static IEnumerable<string> Views()
    {
        foreach (var f in Directory.EnumerateFiles(TestPaths.WebProject(), "*.cshtml", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(TestPaths.WebProject(), f);
            var parts = rel.Split(Path.DirectorySeparatorChar);
            if (parts.Any(p => p is "bin" or "obj" or "wwwroot" or "node_modules")) continue;
            var name = Path.GetFileName(f);
            if (name.StartsWith("_ViewImports") || name.StartsWith("_ViewStart")) continue;
            yield return f;
        }
    }

    // ----- localization ------------------------------------------------------------------------------------

    // Values that are legitimately identical in both languages (proper nouns, unit symbols, technical tokens).
    private static readonly HashSet<string> IdenticalAllowed = new(StringComparer.Ordinal) { "shared.english" };

    [Fact]
    public void English_and_Bangla_files_have_identical_keys_and_no_empty_values()
    {
        var problems = new List<string>();
        var bnDir = TestPaths.WebProject("Resources", "i18n", "bn");
        foreach (var file in I18nFiles())
        {
            if (!File.Exists(Path.Combine(bnDir, file))) { problems.Add("missing bn/" + file); continue; }
            var en = LoadI18n("en", file);
            var bn = LoadI18n("bn", file);
            problems.AddRange(en.Keys.Except(bn.Keys).Select(k => $"{file}: '{k}' missing in bn"));
            problems.AddRange(bn.Keys.Except(en.Keys).Select(k => $"{file}: '{k}' missing in en"));
            problems.AddRange(en.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => $"{file}: '{kv.Key}' empty in en"));
            problems.AddRange(bn.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => $"{file}: '{kv.Key}' empty in bn"));
        }
        foreach (var file in Directory.EnumerateFiles(bnDir, "*.json").Select(Path.GetFileName))
            if (!File.Exists(Path.Combine(TestPaths.WebProject("Resources", "i18n", "en"), file!))) problems.Add("missing en/" + file);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Take(40)));
    }

    [Fact]
    public void Bangla_values_are_translated_not_copies_of_the_English_text()
    {
        var letters = new Regex("[A-Za-z]{3,}");
        var placeholders = new Regex(@"\{\d+\}|<[^>]+>");
        var copies = new List<string>();
        foreach (var file in I18nFiles())
        {
            var en = LoadI18n("en", file);
            var bn = LoadI18n("bn", file);
            foreach (var (key, value) in en)
            {
                if (!bn.TryGetValue(key, out var other) || IdenticalAllowed.Contains(key)) continue;
                if (value == other && letters.IsMatch(placeholders.Replace(value, ""))) copies.Add($"{file}: {key}");
            }
        }
        Assert.True(copies.Count == 0, "Untranslated (identical) Bangla values: " + string.Join(", ", copies.Take(40)));
    }

    [Fact]
    public void Every_literal_localizer_key_used_in_views_and_code_exists_in_both_languages()
    {
        var all = I18nFiles().SelectMany(f => LoadI18n("en", f).Keys).ToHashSet();
        var allBn = I18nFiles().SelectMany(f => LoadI18n("bn", f).Keys).ToHashSet();
        var call = new Regex(@"\b(?:L|Loc|_l|Localizer\.Get)\(\s*""([a-z][\w]*(?:\.[\w]+)+)""");
        var missing = new SortedSet<string>();
        var web = TestPaths.WebProject();
        foreach (var file in Directory.EnumerateFiles(web, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".cs") || f.EndsWith(".cshtml")))
        {
            var parts = Path.GetRelativePath(web, file).Split(Path.DirectorySeparatorChar);
            if (parts.Any(p => p is "bin" or "obj" or "wwwroot")) continue;
            foreach (Match m in call.Matches(File.ReadAllText(file)))
            {
                var key = m.Groups[1].Value;
                if (!all.Contains(key) || !allBn.Contains(key)) missing.Add(key);
            }
        }
        Assert.True(missing.Count == 0, "Localizer keys without en+bn text: " + string.Join(", ", missing.Take(40)));
    }

    // Technical tokens that are deliberately not translated (protocol names, example hosts, API field names).
    private static readonly HashSet<string> UntranslatedTechnical = new(StringComparer.OrdinalIgnoreCase)
    {
        "SMS", "val_id", "bank_tran_id", "IPN", "e.g., smtp.gmail.com, smtp.office365.com, smtp.mailgun.org",
        "Common: 587 (TLS), 465 (SSL), 25", "993 (SSL) or 143", "Host: smtp.gmail.com", "Port: 587", "SSL: Enabled",
        "smtp.gmail.com", "01XXXXXXXXX", "WhatsApp", "Facebook", "LinkedIn", "Twitter", "Instagram", "YouTube", "HTML", "URL", "SEO", "CSS", "JSON"
    };

    private static readonly Regex Tag = new(@"<[a-zA-Z/!][^>]*>", RegexOptions.Compiled);
    private static readonly Regex Attr = new(@"\b(?:placeholder|title|alt|aria-label|data-confirm)=""([^""@]*[A-Za-z]{3,}[^""@]*)""", RegexOptions.Compiled);
    private static readonly Regex CodeLike = new(@"[\[\]=;{}]|=>|\)\)|\bnull\b|\bvar\b|\?\s.*:\s", RegexOptions.Compiled);

    private static string Mask(string source)
    {
        var s = Regex.Replace(source, @"<script\b.*?</script>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<style\b.*?</style>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"@\*.*?\*@", " ", RegexOptions.Singleline);
        s = Regex.Replace(s, @"^@\{.*?^\}", " ", RegexOptions.Singleline | RegexOptions.Multiline);
        s = Regex.Replace(s, @"^\s*@(inject|model|using|inherits|addTagHelper|functions|implements|namespace)\b.*$", " ", RegexOptions.Multiline);
        return s;
    }

    private static bool IsHardcodedEnglish(string raw)
    {
        var text = Regex.Replace(System.Net.WebUtility.HtmlDecode(raw), @"\s+", " ").Trim();
        if (!Regex.IsMatch(text, "[A-Za-z]{3,}") || CodeLike.IsMatch(text)) return false;
        if (text.StartsWith("http") || text.StartsWith('/')) return false;
        if (Regex.IsMatch(text, @"^[\w\-.]+\.(png|jpg|svg|js|css)$")) return false;
        if (text is "true" or "false") return false;
        return !UntranslatedTechnical.Contains(text);
    }

    [Fact]
    public void Views_contain_no_hardcoded_English_text_nodes_or_visible_attributes()
    {
        var offenders = new List<string>();
        foreach (var file in Views())
        {
            var masked = Mask(File.ReadAllText(file));
            var pos = 0;
            foreach (Match tag in Tag.Matches(masked))
            {
                if (tag.Index > pos)
                {
                    var text = masked[pos..tag.Index];
                    if (!text.Contains('@') && IsHardcodedEnglish(text))
                        offenders.Add($"{Path.GetRelativePath(TestPaths.WebProject(), file)}: {text.Trim()}");
                }
                pos = tag.Index + tag.Length;
            }
            foreach (Match m in Attr.Matches(masked))
                if (IsHardcodedEnglish(m.Groups[1].Value))
                    offenders.Add($"{Path.GetRelativePath(TestPaths.WebProject(), file)}: [attr] {m.Groups[1].Value}");
        }
        Assert.True(offenders.Count == 0, "Hard-coded English in views:" + Environment.NewLine + string.Join(Environment.NewLine, offenders.Take(40)));
    }

    // ----- design system -----------------------------------------------------------------------------------

    // <input type="color"> needs a literal #rrggbb value, so the theme editor keeps a neutral fallback.
    private static readonly string[] HexAllowedViews =
    {
        Path.Combine("Areas", "Admin", "Views", "SiteSettings", "Theme.cshtml"),
        Path.Combine("Areas", "Admin", "Views", "SiteSettings", "_Field.cshtml")
    };

    [Fact]
    public void Views_never_hardcode_hex_colors()
    {
        var hex = new Regex(@"#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3})(?![\w-])");
        var anchorContext = new Regex(@"(href|target|data-[\w-]+|for|aria-\w+|action|src)\s*=\s*[""'][^""']*$");
        var offenders = new List<string>();
        foreach (var file in Views())
        {
            var rel = Path.GetRelativePath(TestPaths.WebProject(), file);
            if (HexAllowedViews.Contains(rel)) continue;
            var text = Regex.Replace(File.ReadAllText(file), @"@\*.*?\*@", " ", RegexOptions.Singleline);
            foreach (Match m in hex.Matches(text))
            {
                var before = text[Math.Max(0, m.Index - 40)..m.Index];
                if (anchorContext.IsMatch(before)) continue;
                offenders.Add($"{rel}: {m.Value}");
            }
        }
        Assert.True(offenders.Count == 0, "Hard-coded hex colors in views: " + string.Join(", ", offenders.Take(30)));
    }

    [Fact]
    public void Dark_mode_choice_is_persisted_in_both_localStorage_and_a_cookie_and_applied_before_paint()
    {
        var js = File.ReadAllText(TestPaths.WebProject("wwwroot", "js", "bakkah.js"));
        Assert.Contains("localStorage.setItem(THEME_KEY", js);
        Assert.Contains("document.cookie = THEME_KEY", js);
        Assert.Contains("max-age=31536000", js);
        Assert.Contains("[data-theme-toggle]", js);

        // The server renders the cookie value into <html data-theme>, so the first paint already has the right theme.
        var page = File.ReadAllText(TestPaths.WebProject("Views", "BakkahPage.cs"));
        Assert.Contains("Cookies[\"bk-theme\"]", page);
    }

    // ----- authorization -----------------------------------------------------------------------------------

    private static bool Declares(MemberInfo m) =>
        m.GetCustomAttributes(true).Any(a => a is IAuthorizeData || a is IAllowAnonymous);

    private static bool ReturnsActionResult(MethodInfo m) =>
        typeof(IActionResult).IsAssignableFrom(m.ReturnType)
        || (m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
            && typeof(IActionResult).IsAssignableFrom(m.ReturnType.GetGenericArguments()[0]));

    [Fact]
    public void Every_action_of_every_concrete_controller_is_explicitly_protected_or_explicitly_anonymous()
    {
        var web = typeof(BookingControllerBase).Assembly;
        var undeclared = new List<string>();
        foreach (var type in web.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(Controller).IsAssignableFrom(t)))
        {
            var classLevel = type.GetCustomAttributes(true).Any(a => a is IAuthorizeData || a is IAllowAnonymous)
                             || Inherits(type, t => Declares(t));
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.DeclaringType == typeof(Controller) || method.DeclaringType == typeof(ControllerBase) || method.DeclaringType == typeof(object)) continue;
                if (method.IsSpecialName || method.GetCustomAttribute<NonActionAttribute>() != null || !ReturnsActionResult(method)) continue;
                if (!classLevel && !Declares(method)) undeclared.Add($"{type.Name}.{method.Name}");
            }
        }
        Assert.True(undeclared.Count == 0,
            "Actions with no [HasPermission]/[Authorize]/[AllowAnonymous] (add one, even if only [AllowAnonymous] for public pages): "
            + string.Join(", ", undeclared));
    }

    private static bool Inherits(Type type, Func<Type, bool> predicate)
    {
        for (var t = type.BaseType; t != null && t != typeof(Controller) && t != typeof(ControllerBase) && t != typeof(object); t = t.BaseType)
            if (predicate(t)) return true;
        return false;
    }

    [Fact]
    public void Every_controller_derived_from_the_booking_base_is_protected_at_class_or_action_level()
    {
        var web = typeof(BookingControllerBase).Assembly;
        var derived = web.GetTypes().Where(t => !t.IsAbstract && typeof(BookingControllerBase).IsAssignableFrom(t)).ToList();
        Assert.NotEmpty(derived);
        foreach (var type in derived)
        {
            var classLevel = Declares(type) || Inherits(type, Declares);
            var unprotected = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && m.GetCustomAttribute<NonActionAttribute>() == null && ReturnsActionResult(m))
                .Where(m => !classLevel && !Declares(m))
                .Select(m => m.Name).ToList();
            Assert.True(unprotected.Count == 0, $"{type.Name}: unprotected actions {string.Join(", ", unprotected)}");
        }
    }

    [Fact]
    public void State_changing_actions_validate_the_antiforgery_token()
    {
        var web = typeof(BookingControllerBase).Assembly;
        var missing = new List<string>();
        foreach (var type in web.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(Controller).IsAssignableFrom(t)))
        {
            var autoValidate = type.GetCustomAttributes(true).Concat(type.GetCustomAttributes(true)).Any(a => a is AutoValidateAntiforgeryTokenAttribute or ValidateAntiForgeryTokenAttribute or IgnoreAntiforgeryTokenAttribute);
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (!method.GetCustomAttributes<HttpPostAttribute>().Any() || method.GetCustomAttribute<NonActionAttribute>() != null) continue;
                var safe = autoValidate
                           || method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() != null
                           || method.GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>() != null
                           || method.GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>() != null
                           || method.GetCustomAttribute<AllowAnonymousAttribute>() != null;
                if (!safe) missing.Add($"{type.Name}.{method.Name}");
            }
        }
        Assert.True(missing.Count == 0, "POST actions with no antiforgery declaration: " + string.Join(", ", missing.Take(40)));
    }

    // ----- repository hygiene ------------------------------------------------------------------------------

    [Fact]
    public void Runtime_logs_are_gitignored_so_they_can_never_be_committed()
    {
        var ignore = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".gitignore"));
        Assert.Contains("logs/", ignore);
        Assert.Contains("*.log", ignore);
    }

    [Fact]
    public void Migrations_contain_no_former_owner_branding()
    {
        var forbidden = new[] { "North" + " " + "Avenue", "North" + "Avenue" };
        var acronym = new Regex("(?<![A-Za-z0-9])" + "N" + "A" + "P" + "(?![A-Za-z0-9])");
        var dir = TestPaths.Src("BakkahHolding.Infrastructure", "Migrations");
        Assert.True(Directory.Exists(dir));
        var hits = new List<string>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            if (forbidden.Any(f => text.Contains(f, StringComparison.OrdinalIgnoreCase)) || acronym.IsMatch(text))
                hits.Add(Path.GetFileName(file));
        }
        Assert.True(hits.Count == 0, "Branding in migrations: " + string.Join(", ", hits));
    }

    [Fact]
    public void Documentation_files_referenced_by_the_code_exist()
    {
        foreach (var doc in new[] { "ARCHITECTURE.md", "DESIGN-SYSTEM.md", "PAYMENTS.md", "OPERATIONS.md" })
            Assert.True(File.Exists(Path.Combine(TestPaths.RepoRoot, "docs", doc)), "docs/" + doc + " is missing");
        var readme = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "README.md"));
        Assert.True(readme.Length > 1500, "README.md is still a stub");
    }
}
