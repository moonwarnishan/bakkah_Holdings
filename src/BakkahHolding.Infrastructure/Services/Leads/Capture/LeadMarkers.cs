using System.Text;

namespace BakkahHolding.Infrastructure.Services.Leads.Capture;

/// <summary>
/// Idempotency markers and text helpers shared by the LM1 services. A lead created from (or merged with) a legacy Consult / Contact
/// carries the marker in <c>LeadActivity.MessageId</c> (indexed), so the legacy migrator never imports the same row twice,
/// even when the row was merged into an existing lead (no Lead.LegacyXxxId in that case).
/// </summary>
public static class LeadMarkers
{
    public static string Consult(int id) => "legacy-consult:" + id;
    public static string Contact(int id) => "legacy-contact:" + id;

    /// <summary>Trim, drop control characters (keeps new lines and tabs as spaces) and cut to <paramref name="max"/>. Null when empty.</summary>
    public static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var sb = new StringBuilder(Math.Min(value.Length, max));
        foreach (var ch in value.Trim())
        {
            if (sb.Length >= max) break;
            if (ch == '\r') continue;
            if (ch == '\n') { sb.Append('\n'); continue; }
            if (ch == '\t') { sb.Append(' '); continue; }
            if (char.IsControl(ch)) continue;
            sb.Append(ch);
        }
        var s = sb.ToString().Trim();
        return s.Length == 0 ? null : s;
    }

    public static string? Cut(string? value, int max) => value == null ? null : (value.Length <= max ? value : value[..max]);
}
