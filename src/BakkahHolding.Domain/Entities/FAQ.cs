using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class FAQ : BaseEntity
{
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public string? QuestionBn { get; set; }
    public string? AnswerBn { get; set; }
    public int? CategoryId { get; set; }
    public int Order { get; set; } = 0;
    public bool IsActive { get; set; } = true;

    // Navigation properties
    public virtual FAQCategory? Category { get; set; }
}
