using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace RentalManagement.Services.Rag;

[ApiController]
[Authorize(Roles = "TENANT")]
[Route("api/rag")]
public class QuestionsController(FaqRetriever retriever, OllamaClient ollama) : ControllerBase
{
    private const string MissingAnswer = "Mình chưa có đủ thông tin trong tài liệu để trả lời câu hỏi này.";

    [HttpPost("ask")]
    public async Task<ActionResult<ApiResponse<QuestionAnswer>>> Ask(QuestionRequest request, CancellationToken cancellationToken)
    {
        var question = request.Question.Trim();
        var faq = retriever.Find(question);
        if (faq is null)
            return ApiResponse<QuestionAnswer>.Ok(new(MissingAnswer, []));

        try
        {
            var answer = await ollama.GenerateAsync(question, faq, cancellationToken);
            return string.IsNullOrWhiteSpace(answer)
                ? ApiResponse<QuestionAnswer>.Ok(new(MissingAnswer, []))
                : ApiResponse<QuestionAnswer>.Ok(new(answer, [new(faq.Id, faq.Title)]));
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or NotSupportedException ||
                                           exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return StatusCode(503, ApiResponse<QuestionAnswer>.Fail(
                "Dịch vụ hỏi đáp đang gián đoạn. Vui lòng thử lại.", 503));
        }
    }
}

public record QuestionRequest([Required, StringLength(500)] string Question);
public record QuestionSource(string Id, string Title);
public record QuestionAnswer(string Answer, QuestionSource[] Sources);

public record ApiResponse<T>(bool Success, string Message, T? Data, int StatusCode)
{
    public static ApiResponse<T> Ok(T data) => new(true, "Thao tác thành công", data, 200);
    public static ApiResponse<T> Fail(string message, int status) => new(false, message, default, status);
}