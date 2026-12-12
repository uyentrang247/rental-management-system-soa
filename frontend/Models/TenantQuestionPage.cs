namespace RentalManagement.Frontend.Models;

public class TenantQuestionPage
{
    public string Question { get; init; } = "";
    public string? SessionId { get; set; }
    public TenantQuestionAnswer? Result { get; set; }
    public string? Error { get; set; }
}

public record TenantQuestionAnswer(
    string Answer,
    TenantQuestionSource[] Sources,
    string? SessionId = null,
    long? MessageId = null,
    string[]? FollowUpSuggestions = null);

public record TenantQuestionSource(
    string Id,
    string Title,
    string? DocumentTitle = null,
    int? PageNumber = null);
