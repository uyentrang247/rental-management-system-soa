using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;

namespace RentalManagement.Services.Rag.Controllers;

/// <summary>
/// API Quản trị Kho Tri Thức (Nội quy, Biểu giá, Chính sách) dành cho Chủ trọ (LANDLORD) và Quản trị viên (ADMIN).
/// Tự động tách biệt dữ liệu theo LandlordId và BranchId, hỗ trợ upload .docx / .pdf / .md / .txt và quản lý phiên bản.
/// </summary>
[ApiController]
[Authorize(Roles = "ADMIN,LANDLORD")]
[Route("api/rag")]
public class DocumentsController(
    RagVectorStore store,
    DocumentIngestionService ingestion,
    IEmbeddingClient embeddingClient,
    RagResponseCache? responseCache = null) : ControllerBase
{
    [HttpGet("documents")]
    public ActionResult<ApiResponse<List<KnowledgeDocument>>> List([FromQuery] bool includeArchived = false)
    {
        var (userId, isAdmin) = GetActor();
        var docs = store.GetDocuments(isAdmin ? null : userId, includeArchived);
        return ApiResponse<List<KnowledgeDocument>>.Ok(docs);
    }

    [HttpPost("documents/text")]
    public async Task<ActionResult<ApiResponse<KnowledgeDocument>>> CreateFromText(
        [FromBody] UploadTextDocumentRequest request,
        CancellationToken cancellationToken)
    {
        var (userId, isAdmin) = GetActor();
        var username = User.FindFirstValue(ClaimTypes.Name) ?? $"user-{userId}";

        try
        {
            var landlordId = isAdmin && request.BranchId is null ? 0 : userId;
            var accessScope = isAdmin && request.BranchId is null ? "SYSTEM_PUBLIC" : "TENANT_BRANCH";

            var doc = await ingestion.IngestTextAsync(
                landlordId: landlordId,
                branchId: request.BranchId,
                title: request.Title,
                category: request.Category ?? "NOI_QUY",
                fileName: request.FileName ?? $"{request.Title}.md",
                content: request.Content,
                accessScope: accessScope,
                createdBy: username,
                effectiveDate: request.EffectiveDate,
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);

            responseCache?.Invalidate(landlordId);
            return StatusCode(201, ApiResponse<KnowledgeDocument>.Ok(doc));
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            return BadRequest(ApiResponse<KnowledgeDocument>.Fail(ex.Message, 400));
        }
    }

    [HttpPost("documents/upload")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<KnowledgeDocument>>> UploadFile(
        IFormFile file,
        [FromForm] string? title,
        [FromForm] string? category,
        [FromForm] long? branchId,
        [FromForm] string? effectiveDate,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(ApiResponse<KnowledgeDocument>.Fail("Vui lòng chọn tệp tài liệu (.md, .txt, .docx, .pdf).", 400));

        if (!DocumentExtractor.IsSupportedExtension(file.FileName))
            return BadRequest(ApiResponse<KnowledgeDocument>.Fail("Định dạng tệp không được hỗ trợ. Chỉ chấp nhận .md, .txt, .docx, .pdf.", 400));

        var (userId, isAdmin) = GetActor();
        var username = User.FindFirstValue(ClaimTypes.Name) ?? $"user-{userId}";
        var docTitle = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(file.FileName)
            : title.Trim();

        try
        {
            var landlordId = isAdmin && branchId is null ? 0 : userId;
            var accessScope = isAdmin && branchId is null ? "SYSTEM_PUBLIC" : "TENANT_BRANCH";

            await using var stream = file.OpenReadStream();
            var doc = await ingestion.IngestFileAsync(
                landlordId: landlordId,
                branchId: branchId,
                title: docTitle,
                category: category ?? "NOI_QUY",
                fileName: file.FileName,
                fileStream: stream,
                accessScope: accessScope,
                createdBy: username,
                effectiveDate: effectiveDate,
                cancellationToken: cancellationToken);

            responseCache?.Invalidate(landlordId);
            return StatusCode(201, ApiResponse<KnowledgeDocument>.Ok(doc));
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            return BadRequest(ApiResponse<KnowledgeDocument>.Fail(ex.Message, 400));
        }
    }

    [HttpDelete("documents/{id:long}")]
    public ActionResult<ApiResponse<object>> Delete(long id)
    {
        var (userId, isAdmin) = GetActor();
        var deleted = store.DeleteDocument(id, isAdmin ? null : userId);
        if (!deleted)
            return NotFound(ApiResponse<object>.Fail("Không tìm thấy tài liệu hoặc bạn không có quyền xóa tài liệu này.", 404));

        responseCache?.Invalidate(isAdmin ? null : userId);
        return ApiResponse<object>.Ok(new { id, deleted = true });
    }

    [HttpGet("unanswered")]
    public ActionResult<ApiResponse<List<UnansweredQuestionItem>>> Unanswered([FromQuery] int limit = 30)
    {
        var (userId, isAdmin) = GetActor();
        var items = store.GetUnansweredQuestions(isAdmin ? null : userId, Math.Clamp(limit, 1, 100));
        return ApiResponse<List<UnansweredQuestionItem>>.Ok(items);
    }

    [HttpGet("stats")]
    public ActionResult<ApiResponse<RagStatsSummary>> Stats()
    {
        var (userId, isAdmin) = GetActor();
        var stats = store.GetStats(isAdmin ? null : userId, embeddingClient.ModelName);
        return ApiResponse<RagStatsSummary>.Ok(stats);
    }

    private (long UserId, bool IsAdmin) GetActor()
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "";
        return (userId, role.Equals("ADMIN", StringComparison.OrdinalIgnoreCase));
    }
}
