namespace BakkahHolding.Domain.Enums;

// Lead (CRM) enums. Stored as int; append new members at the end, never renumber.

/// <summary>Pipeline stage kind. Open stages are work in progress; Won and Lost are terminal (closed).</summary>
public enum LeadStageType { Open = 0, Won = 1, Lost = 2 }

public enum LeadTemperature { Cold = 0, Warm = 1, Hot = 2 }

/// <summary>What the lead wants. Drives assignment rules, conversion target and reports.</summary>
public enum LeadInterestType
{
    Unknown = 0,
    BuyProperty = 1,
    RentProperty = 2,
    Project = 3,
    Service = 4,
    Consultation = 5,
    General = 6,
    Newsletter = 7
}

public enum LeadTimeline { Unknown = 0, Immediate = 1, WithinOneMonth = 2, OneToThreeMonths = 3, ThreeToSixMonths = 4, SixPlusMonths = 5 }

/// <summary>Channel family of a source. Admins may add sources of any kind.</summary>
public enum LeadSourceKind
{
    Website = 0,
    Phone = 1,
    WalkIn = 2,
    Manual = 3,
    CsvImport = 4,
    Referral = 5,
    Newsletter = 6,
    Email = 7,
    Other = 8
}

public enum LeadActivityType
{
    Created = 0,
    DuplicateMerged = 1,
    StageChanged = 2,
    Assigned = 3,
    Call = 4,
    Email = 5,
    EmailInbound = 6,
    WhatsAppManual = 7,
    Meeting = 8,
    SiteVisit = 9,
    Note = 10,
    Ai = 11,
    TaskCreated = 12,
    TaskCompleted = 13,
    ScoreChanged = 14,
    TagChanged = 15,
    Converted = 16,
    Merged = 17,
    Unmerged = 18,
    Reopened = 19,
    SlaBreached = 20,
    StaleAlert = 21,
    ConsentRecorded = 22,
    DocumentAdded = 23,
    FormSubmitted = 24,
    Anonymized = 25,
    UserLinked = 26,
    FieldsUpdated = 27,
    Escalated = 28
}

public enum LeadActivityDirection { None = 0, Inbound = 1, Outbound = 2 }

public enum LeadTaskType { FollowUp = 0, Call = 1, Email = 2, Meeting = 3, SiteVisit = 4, Other = 5 }

public enum LeadTaskStatus { Open = 0, Done = 1, Cancelled = 2 }

public enum LeadTaskPriority { Low = 0, Normal = 1, High = 2 }

public enum LeadAssignmentStrategy
{
    /// <summary>Always the rule's AssignToUserId.</summary>
    SpecificUser = 0,
    /// <summary>Rotate over the rule's pool members.</summary>
    RoundRobinPool = 1,
    /// <summary>Rotate over the members of the rule's team.</summary>
    RoundRobinTeam = 2
}

/// <summary>What a score rule tests. Param carries the operand (source code, interest name, amount, keyword ...).</summary>
public enum LeadScoreCondition
{
    SourceIs = 0,
    InterestTypeIs = 1,
    TimelineIs = 2,
    BudgetAtLeast = 3,
    HasPhone = 4,
    HasEmail = 5,
    MessageContains = 6,
    ActivityLogged = 7,
    DuplicateSubmission = 8,
    StageIs = 9,
    TagIs = 10,
    HasPropertyOrProject = 11
}

public enum LeadConsentPurpose { Contact = 0, Marketing = 1 }

/// <summary>Why a score is being recomputed (feeds the scoring engine).</summary>
public enum LeadScoreTrigger { Created = 0, Updated = 1, ActivityLogged = 2, DuplicateSubmission = 3, StageChanged = 4, Manual = 5, Recompute = 6 }

public enum LeadNotificationKind
{
    NewLeadAssigned = 0,
    DuplicateMerged = 1,
    TaskReminder = 2,
    TaskOverdue = 3,
    SlaBreach = 4,
    SlaEscalation = 5,
    StaleLead = 6,
    LeadReassigned = 7,
    LeadWon = 8,
    InboundReply = 9,
    UnassignedLead = 10
}

// ---- AI ----

public enum AiProviderKind
{
    Anthropic = 0,
    OpenAi = 1,
    Gemini = 2,
    AzureOpenAi = 3,
    OpenRouter = 4,
    CustomOpenAiCompatible = 5
}

public enum AiFeature { Summary = 0, SuggestReply = 1, NextBestAction = 2, ScoreAssist = 3, ExtractFields = 4, Translate = 5, TestConnection = 6 }

public enum AiRunStatus { Success = 0, Failed = 1, Blocked = 2, CapReached = 3, Disabled = 4 }
