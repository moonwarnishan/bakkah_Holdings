using BakkahHolding.Application.Settings;

namespace BakkahHolding.Web.Services.SettingsCms;

public enum FieldKind { Text, TextArea, Email, Url, Tel, Number, Select, Switch, Image, Color }

public sealed record FieldOption(string Value, string LabelKey);

/// <summary>Describes one input of a settings screen. For bilingual fields <see cref="Key"/> is the ".en" key.</summary>
public sealed record FieldSpec(
    string Key,
    string LabelKey,
    FieldKind Kind = FieldKind.Text,
    string? HintKey = null,
    bool Bilingual = false,
    int Rows = 3,
    bool Required = false,
    IReadOnlyList<FieldOption>? Options = null,
    string? Accept = null,
    string? Placeholder = null,
    int? Max = null)
{
    public string BnKey => Key.EndsWith(".en", StringComparison.Ordinal) ? Key[..^3] + ".bn" : Key + ".bn";
}

/// <summary>Model of every generic settings screen: current (or re-posted) values and per-key errors.</summary>
public sealed class SettingsFormViewModel
{
    public string Group { get; init; } = "";
    public string Action { get; init; } = "";
    public string TitleKey { get; init; } = "";
    public string DescriptionKey { get; init; } = "";
    public IReadOnlyList<FieldSection> Sections { get; init; } = Array.Empty<FieldSection>();
    public Dictionary<string, string> Values { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Errors { get; init; } = new(StringComparer.Ordinal);

    public string Value(string key) => Values.TryGetValue(key, out var v) ? v : "";
    public string? Error(string key) => Errors.TryGetValue(key, out var e) ? e : null;
    public bool HasErrors => Errors.Count > 0;
    public bool IsOn(string key) => string.Equals(Value(key), "true", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Model of the _Field partial.</summary>
public sealed record FieldVm(SettingsFormViewModel Form, FieldSpec Spec);

public sealed class SocialRowVm
{
    public string Key { get; set; } = "";
    public string Url { get; set; } = "";
    public string? LabelEn { get; set; }
    public string LabelBn { get; set; } = "";
}

public sealed class SocialFormViewModel
{
    public List<SocialRowVm> Rows { get; init; } = new();
    public string? Error { get; init; }
    public static readonly string[] SuggestedKeys =
        { "facebook", "x", "instagram", "linkedin", "youtube", "tiktok", "whatsapp", "telegram", "pinterest", "website" };
}

public sealed class ThemeFormViewModel
{
    public Dictionary<string, string> Values { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Errors { get; init; } = new(StringComparer.Ordinal);
    public string Value(string key) => Values.TryGetValue(key, out var v) ? v : "";
    public string? Error(string key) => Errors.TryGetValue(key, out var e) ? e : null;
    public IReadOnlyList<ThemeTokenDefinition> Tokens => ThemeTokens.All;
}

public sealed class MenuItemFormModel
{
    public int Id { get; set; }
    public BakkahHolding.Domain.Enums.MenuLocation Location { get; set; }
    public int? ParentId { get; set; }
    public string? LabelEn { get; set; }
    public string? LabelBn { get; set; }
    public string? Url { get; set; }
    public bool RequiresAuth { get; set; }
    public string? PermissionKey { get; set; }
    public bool OpenInNewTab { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class MenuIndexViewModel
{
    public BakkahHolding.Domain.Enums.MenuLocation Location { get; init; }
    public IReadOnlyList<BakkahHolding.Domain.Entities.MenuItem> Items { get; init; } = Array.Empty<BakkahHolding.Domain.Entities.MenuItem>();
}

public sealed class MenuEditViewModel
{
    public MenuItemFormModel Form { get; init; } = new();
    public IReadOnlyList<BakkahHolding.Domain.Entities.MenuItem> ParentOptions { get; init; } = Array.Empty<BakkahHolding.Domain.Entities.MenuItem>();
    public bool IsNew => Form.Id == 0;
}

public sealed class PageFormModel
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public string? TitleBn { get; set; }
    public string? Slug { get; set; }
    public string? Content { get; set; }
    public string? ContentBn { get; set; }
    public string? Description { get; set; }
    public string? DescriptionBn { get; set; }
    public string? MetaTitle { get; set; }
    public string? MetaTitleBn { get; set; }
    public string? MetaDescription { get; set; }
    public string? MetaDescriptionBn { get; set; }
    public BakkahHolding.Domain.Entities.PageTemplate Template { get; set; }
    public bool IsActive { get; set; } = true;
}
