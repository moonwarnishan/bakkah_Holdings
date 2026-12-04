namespace BakkahHolding.Domain.Constants;

/// <summary>Codes of the seeded (system) lead sources. Code paths refer to sources by these codes, never by id.</summary>
public static class LeadSourceCodes
{
    public const string WebsiteProperty = "website-property";
    public const string WebsiteProject = "website-project";
    public const string WebsiteContact = "website-contact";
    public const string WebsiteService = "website-service";
    public const string WebsiteBooking = "website-booking";
    public const string Newsletter = "newsletter";
    public const string Phone = "phone";
    public const string WalkIn = "walk-in";
    public const string Manual = "manual";
    public const string CsvImport = "csv-import";
    public const string Referral = "referral";
    public const string Email = "email";
    public const string LegacyConsult = "legacy-consult";
    public const string LegacyContact = "legacy-contact";
}

/// <summary>Codes of the seeded (system) pipeline stages.</summary>
public static class LeadStageCodes
{
    public const string New = "new";
    public const string Contacted = "contacted";
    public const string Qualified = "qualified";
    public const string SiteVisit = "site-visit";
    public const string Negotiation = "negotiation";
    public const string Won = "won";
    public const string Lost = "lost";
}

/// <summary>Design token names allowed for LeadStage.ColorToken / LeadTag.ColorToken (rendered as CSS variables, never hex).</summary>
public static class LeadColorTokens
{
    public static readonly string[] All = { "neutral", "info", "primary", "success", "warning", "danger" };
    public static bool IsValid(string? token) => token != null && Array.IndexOf(All, token) >= 0;
}
