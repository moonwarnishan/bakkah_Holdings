namespace BakkahHolding.Web.Views;

/// <summary>Data for the shared stat card partial (<c>_DashStatCard</c>) used by the dashboard home pages (M2).</summary>
/// <param name="Label">Already localized label.</param>
/// <param name="Value">Already formatted value (number or money).</param>
/// <param name="Icon">Bootstrap Icons name without the "bi-" prefix.</param>
/// <param name="Tone">"" (brand), "success", "warning", "danger" or "info".</param>
/// <param name="Url">Optional local link; the card becomes an anchor.</param>
/// <param name="Sub">Optional small line under the value (already localized).</param>
/// <param name="SubAlert">Render the small line as an alert.</param>
public sealed record DashStat(string Label, string Value, string Icon, string Tone = "", string? Url = null, string? Sub = null, bool SubAlert = false);
