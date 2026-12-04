using System.Globalization;
using BakkahHolding.Infrastructure.Services;

namespace BakkahHolding.Web.Services.LeadJobs;

/// <summary>
/// Task due times are typed in business time (Asia/Dhaka by default) in an HTML datetime-local / date input and stored in UTC.
/// Parsing is culture invariant so the Bangla UI culture can never change the meaning of "2026-12-03T10:00".
/// </summary>
public static class LeadTaskTime
{
    private static readonly string[] DateTimeFormats = { "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm" };

    /// <summary>Business-time text from a datetime-local input to a UTC instant. False when not a valid date and time.</summary>
    public static bool TryParseLocalDateTime(string? text, out DateTime utc)
    {
        utc = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!DateTime.TryParseExact(text.Trim(), DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return false;
        return TryToUtc(local, out utc);
    }

    /// <summary>A date input (yyyy-MM-dd) to the UTC instant at which that business day starts.</summary>
    public static bool TryParseLocalDate(string? text, out DateTime utcStartOfDay)
    {
        utcStartOfDay = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return false;
        return TryToUtc(local.Date, out utcStartOfDay);
    }

    /// <summary>UTC instant to the value of a datetime-local input (business time).</summary>
    public static string ToInputValue(DateTime utc)
    {
        var u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(u, BusinessTime.Zone);
        return local.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>UTC instant to the value of a date input (business time).</summary>
    public static string ToDateInputValue(DateTime utc) => ToInputValue(utc)[..10];

    /// <summary>Default for a new task: the next full hour tomorrow in business time, as a UTC instant.</summary>
    public static DateTime DefaultDueUtc()
    {
        var now = DateTime.UtcNow.AddDays(1);
        return new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc).AddHours(1);
    }

    private static bool TryToUtc(DateTime local, out DateTime utc)
    {
        try
        {
            utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), BusinessTime.Zone);
            return true;
        }
        catch (ArgumentException)
        {
            // A local time that does not exist (daylight saving gap) is rejected rather than guessed.
            utc = default;
            return false;
        }
    }
}
