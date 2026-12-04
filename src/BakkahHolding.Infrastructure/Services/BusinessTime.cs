namespace BakkahHolding.Infrastructure.Services;

/// <summary>
/// The business operates in one time zone (default Asia/Dhaka, UTC+6; override with the configuration key
/// <c>Business:TimeZone</c>). Due dates are calendar dates, so "today" for due dates, late fees, reminders and monthly
/// invoice generation is the calendar date in that zone, not the UTC date.
/// </summary>
public static class BusinessTime
{
    private static TimeZoneInfo _zone = Resolve("Asia/Dhaka");

    public static TimeZoneInfo Zone => _zone;

    /// <summary>Sets the business zone by IANA or Windows id; an unknown id keeps the current zone.</summary>
    public static void Configure(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId)) return;
        try { _zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId.Trim()); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
    }

    /// <summary>The calendar date (time 00:00) in the business zone for a UTC instant.</summary>
    public static DateTime LocalDate(DateTime utc)
    {
        var u = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(u, _zone).Date;
    }

    /// <summary>The UTC instant at which the given business-day (calendar date in the business zone) starts.</summary>
    public static DateTime StartOfDayUtc(DateTime localDate) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDate.Date, DateTimeKind.Unspecified), _zone);

    /// <summary>Exclusive UTC upper bound for "up to and including this business day".</summary>
    public static DateTime EndOfDayUtcExclusive(DateTime localDate) => StartOfDayUtc(localDate.Date.AddDays(1));

    public static DateTime Today => LocalDate(DateTime.UtcNow);

    private static TimeZoneInfo Resolve(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("Bangladesh Standard Time"); }
            catch (Exception ex2) when (ex2 is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return TimeZoneInfo.CreateCustomTimeZone("BDT", TimeSpan.FromHours(6), "Bangladesh", "Bangladesh");
            }
        }
    }
}
