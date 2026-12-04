namespace BakkahHolding.Web.Helpers;

/// <summary>
/// Converts stored UTC times to the business's local time (Bangladesh, UTC+6) for display.
/// </summary>
public static class DisplayTime
{
    public const string ZoneLabel = "Bangladesh time (UTC+6)";

    private static readonly TimeZoneInfo Zone = FindZone();

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    public static string Format(DateTime utc, string format = "dd MMM yyyy, hh:mm:ss tt") =>
        ToLocal(utc).ToString(format);

    /// <summary>Local date at 00:00 -> the matching UTC instant (for date-range filters).</summary>
    public static DateTime LocalDateToUtc(DateTime localDate) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDate.Date, DateTimeKind.Unspecified), Zone);

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Asia/Dhaka", "Bangladesh Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("BD", TimeSpan.FromHours(6), "Bangladesh", "Bangladesh");
    }
}
