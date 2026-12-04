using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.Helpers;

/// <summary>LM2: small view helpers for the lead screens (localizer keys of enums, icons, safe CSS token names).</summary>
public static class LeadPipelineUi
{
    /// <summary>"leads.interest." + camelCase(enum name), matching the keys of leads.json.</summary>
    public static string Key(string prefix, Enum value)
    {
        var name = value.ToString();
        return prefix + char.ToLowerInvariant(name[0]) + name[1..];
    }

    public static string Interest(LeadInterestType v) => Key("leads.interest.", v);
    public static string Temp(LeadTemperature v) => Key("leads.temp.", v);
    public static string StageType(LeadStageType v) => Key("leads.stageType.", v);
    public static string Timeline(LeadTimeline v) => Key("leads.timeline.", v);
    public static string SourceKind(LeadSourceKind v) => Key("leads.sourceKind.", v);
    public static string Activity(LeadActivityType v) => Key("leads.activity.", v);

    /// <summary>Only a known token is ever written into a class attribute.</summary>
    public static string Token(string? token) => LeadColorTokens.IsValid(token) ? token! : "neutral";

    public static string TempToken(LeadTemperature t) => t switch
    {
        LeadTemperature.Hot => "danger",
        LeadTemperature.Warm => "warning",
        _ => "info"
    };

    /// <summary>Bootstrap Icons class for a timeline row.</summary>
    public static string ActivityIcon(LeadActivityType t) => t switch
    {
        LeadActivityType.Created => "bi-plus-circle",
        LeadActivityType.DuplicateMerged => "bi-intersect",
        LeadActivityType.StageChanged => "bi-signpost-split",
        LeadActivityType.Assigned => "bi-person-check",
        LeadActivityType.Call => "bi-telephone",
        LeadActivityType.Email => "bi-envelope-arrow-up",
        LeadActivityType.EmailInbound => "bi-envelope-arrow-down",
        LeadActivityType.WhatsAppManual => "bi-chat-dots",
        LeadActivityType.Meeting => "bi-people",
        LeadActivityType.SiteVisit => "bi-geo-alt",
        LeadActivityType.Note => "bi-sticky",
        LeadActivityType.Ai => "bi-stars",
        LeadActivityType.TaskCreated => "bi-list-task",
        LeadActivityType.TaskCompleted => "bi-check2-square",
        LeadActivityType.ScoreChanged => "bi-speedometer2",
        LeadActivityType.TagChanged => "bi-tags",
        LeadActivityType.Converted => "bi-trophy",
        LeadActivityType.Merged => "bi-diagram-2",
        LeadActivityType.Unmerged => "bi-arrow-counterclockwise",
        LeadActivityType.Reopened => "bi-arrow-repeat",
        LeadActivityType.SlaBreached => "bi-alarm",
        LeadActivityType.StaleAlert => "bi-hourglass-split",
        LeadActivityType.ConsentRecorded => "bi-shield-check",
        LeadActivityType.DocumentAdded => "bi-paperclip",
        LeadActivityType.FormSubmitted => "bi-ui-checks",
        LeadActivityType.Anonymized => "bi-eraser",
        LeadActivityType.UserLinked => "bi-link-45deg",
        LeadActivityType.FieldsUpdated => "bi-pencil-square",
        LeadActivityType.Escalated => "bi-exclamation-triangle",
        _ => "bi-circle"
    };

    /// <summary>Types shown under "calls and messages" in the timeline filter.</summary>
    public static readonly LeadActivityType[] CommTypes =
    {
        LeadActivityType.Call, LeadActivityType.Email, LeadActivityType.EmailInbound, LeadActivityType.WhatsAppManual,
        LeadActivityType.Meeting, LeadActivityType.SiteVisit
    };

    public static string Initials(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var first = parts[0][0];
        var last = parts.Length > 1 ? parts[^1][0] : (char?)null;
        return (first.ToString() + (last?.ToString() ?? string.Empty)).ToUpperInvariant();
    }
}
