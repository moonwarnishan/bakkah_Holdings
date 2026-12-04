using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class EmailTemplate : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string? SubjectBn { get; set; }
    public string Body { get; set; } = string.Empty;
    public string? BodyBn { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public string TemplateType { get; set; } = "General"; // General, Welcome, Newsletter, Notification, etc.
}
