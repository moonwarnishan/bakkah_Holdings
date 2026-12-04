using System.Text.Json;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Infrastructure.Services.Leads.Pipeline;

/// <summary>
/// LM2: (de)serialization of a saved lead-list filter. Only filter fields survive a round trip (no paging, no merged
/// leads, no owner-of-someone-else tricks beyond what the scope allows anyway): the stored JSON is user input, so it is
/// always re-parsed into a LeadSearchQuery and re-serialized before it is stored or applied. The visibility scope is
/// NEVER stored in a view.
/// </summary>
public static class LeadSavedViewJson
{
    public const int MaxLength = 4000;
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false };

    public static string Serialize(LeadSearchQuery query) => JsonSerializer.Serialize(Sanitize(query), Options);

    /// <summary>Null when the JSON is not a valid filter.</summary>
    public static LeadSearchQuery? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxLength) return null;
        try
        {
            var q = JsonSerializer.Deserialize<LeadSearchQuery>(json, Options);
            return q == null ? null : Sanitize(q);
        }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    private static LeadSearchQuery Sanitize(LeadSearchQuery q)
    {
        static string? Trim(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length > max ? s.Trim()[..max] : s.Trim());
        return new LeadSearchQuery
        {
            Q = Trim(q.Q, 100),
            StageIds = q.StageIds?.Where(i => i > 0).Distinct().Take(30).ToList(),
            StageType = q.StageType,
            SourceIds = q.SourceIds?.Where(i => i > 0).Distinct().Take(30).ToList(),
            OwnerUserId = Trim(q.OwnerUserId, 450),
            Unassigned = q.Unassigned,
            Mine = q.Mine,
            TeamId = q.TeamId,
            TagIds = q.TagIds?.Where(i => i > 0).Distinct().Take(30).ToList(),
            Temperature = q.Temperature,
            MinScore = q.MinScore is >= 0 and <= 100 ? q.MinScore : null,
            CreatedFromUtc = q.CreatedFromUtc,
            CreatedToUtc = q.CreatedToUtc,
            FollowUpOverdue = q.FollowUpOverdue,
            FollowUpToday = q.FollowUpToday,
            Stale = q.Stale,
            SlaBreached = q.SlaBreached,
            HasOpenTask = q.HasOpenTask,
            InterestType = q.InterestType,
            PropertyId = q.PropertyId,
            ProjectId = q.ProjectId,
            ServiceItemId = q.ServiceItemId,
            Campaign = Trim(q.Campaign, 200),
            IncludeMerged = false,
            SortBy = Trim(q.SortBy, 20),
            Desc = q.Desc,
            Page = 1,
            PageSize = 25
        };
    }
}
