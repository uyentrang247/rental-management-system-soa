namespace RentalManagement.Frontend.Models;

public class TenantQuestionPage
{
    public string Question { get; init; } = "";
    public TenantQuestionAnswer? Result { get; set; }
    public string? Error { get; set; }
}

public record TenantQuestionAnswer(string Answer, TenantQuestionSource[] Sources);
public record TenantQuestionSource(string Id, string Title);