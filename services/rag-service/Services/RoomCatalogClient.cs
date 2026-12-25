using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

public interface IRoomCatalogClient
{
    Task<List<RetrievedChunk>> GetRelevantRoomChunksAsync(string query, int maxBranches = 4, CancellationToken cancellationToken = default);
}

/// <summary>
/// Nguồn dữ liệu trực tiếp từ Room Service (/api/branches/map) cho Chatbot Guest đa nguồn:
/// Cung cấp thông tin các khu trọ, địa chỉ, khoảng giá, số phòng trống và tiện nghi theo thời gian thực.
/// </summary>
public class RoomCatalogClient(IHttpClientFactory httpClientFactory, ILogger<RoomCatalogClient> logger)
    : IRoomCatalogClient
{
    private static readonly Regex BudgetMillionRegex = new(
        @"(?:duoi|toi da|tam|khoang|<|<=)?\s*(\d+(?:[.,]\d+)?)\s*(?:tr|trieu|m)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public async Task<List<RetrievedChunk>> GetRelevantRoomChunksAsync(
        string query,
        int maxBranches = 4,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("RoomService");
            using var resp = await client.GetAsync("/api/branches/map", cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return [];

            var envelope = await resp.Content.ReadFromJsonAsync<BranchMapEnvelope>(cancellationToken: cancellationToken);
            var branches = envelope?.Data;
            if (envelope?.Success != true || branches is null || branches.Count == 0)
                return [];

            var normQuery = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(query));
            decimal? maxBudget = TryExtractBudgetVnd(normQuery);
            var queryTokens = normQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 2)
                .ToHashSet(StringComparer.Ordinal);

            var scored = branches
                .Select(b => (Branch: b, Score: ScoreBranch(b, normQuery, queryTokens, maxBudget)))
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Branch.AvailableRoomsCount)
                .ThenBy(x => x.Branch.MinPrice ?? decimal.MaxValue)
                .Take(Math.Clamp(maxBranches, 1, 8))
                .ToList();

            var chunks = new List<RetrievedChunk>(scored.Count);
            long syntheticId = -1000;
            foreach (var (branch, score) in scored)
            {
                var content = FormatBranchSummary(branch, maxBudget);
                var chunk = new KnowledgeChunk(
                    Id: syntheticId--,
                    ChunkKey: $"live-branch-{branch.Id}",
                    DocumentId: 0,
                    LandlordId: 0,
                    BranchId: branch.Id,
                    Category: "LIVE_ROOM_CATALOG",
                    DocumentTitle: "Dữ liệu Phòng trống & Chi nhánh trực tiếp (Room Service)",
                    FileName: "room-service:/api/branches/map",
                    HeadingPath: $"{branch.Name} · {branch.Address}",
                    ArticleNumber: null,
                    PageNumber: null,
                    ChunkIndex: 0,
                    Content: content,
                    NormalizedContent: TextChunker.NormalizeVietnamese(content),
                    ParentContent: content,
                    TokenCount: content.Length / 4,
                    EmbeddingModel: string.Empty,
                    EmbeddingDimension: 0,
                    Embedding: null,
                    IsActive: true);

                chunks.Add(new RetrievedChunk(
                    Chunk: chunk,
                    FinalScore: Math.Max(0.05, score),
                    SparseScore: score,
                    DenseScore: 0,
                    RrfScore: Math.Max(0.05, score),
                    SparseRank: null,
                    DenseRank: null));
            }

            return chunks;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException)
        {
            logger.LogWarning("Không thể tải danh mục phòng từ Room Service cho Guest RAG ({ErrorType}).", ex.GetType().Name);
            return [];
        }
    }

    public static decimal? TryExtractBudgetVnd(string normalizedQuery)
    {
        var match = BudgetMillionRegex.Match(normalizedQuery);
        if (!match.Success) return null;
        var raw = match.Groups[1].Value.Replace(',', '.');
        if (decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var millions)
            && millions > 0 && millions <= 50)
        {
            return millions * 1_000_000m;
        }
        return null;
    }

    private static double ScoreBranch(BranchMapItem b, string normQuery, HashSet<string> queryTokens, decimal? maxBudget)
    {
        double score = b.AvailableRoomsCount > 0 ? 0.35 : 0.05;

        var searchable = TextChunker.NormalizeVietnamese(
            $"{b.Name} {b.Address} {b.District} {b.City} {b.Landmark} {b.Description} " +
            string.Join(' ', (b.AvailableRooms ?? []).Select(r => $"{r.RoomCode} {r.Name} {r.RoomType} {r.Amenities}")));

        int hits = 0;
        foreach (var tok in queryTokens)
        {
            if (searchable.Contains(tok, StringComparison.Ordinal))
                hits++;
        }
        if (queryTokens.Count > 0)
            score += Math.Min(1.2, (double)hits / queryTokens.Count * 1.2);

        if (maxBudget.HasValue)
        {
            var matchingBudgetRooms = (b.AvailableRooms ?? []).Count(r => !r.IsReserved && r.BasePrice <= maxBudget.Value);
            if (matchingBudgetRooms > 0)
                score += 1.0 + Math.Min(0.5, matchingBudgetRooms * 0.1);
            else if (b.MinPrice.HasValue && b.MinPrice.Value > maxBudget.Value)
                score -= 0.4;
        }

        if (normQuery.Contains("gia re", StringComparison.Ordinal) || normQuery.Contains("re nhat", StringComparison.Ordinal))
        {
            if (b.MinPrice.HasValue && b.MinPrice.Value <= 2_500_000m)
                score += 0.6;
        }

        return score;
    }

    private static string FormatBranchSummary(BranchMapItem b, decimal? maxBudget)
    {
        var sb = new StringBuilder();
        sb.Append($"Khu trọ: {b.Name} | Địa chỉ: {b.Address}");
        if (!string.IsNullOrWhiteSpace(b.District)) sb.Append($", {b.District}");
        if (!string.IsNullOrWhiteSpace(b.Landmark)) sb.Append($" | Gần: {b.Landmark}");
        sb.AppendLine();

        var priceRange = (b.MinPrice.HasValue && b.MaxPrice.HasValue)
            ? (b.MinPrice == b.MaxPrice
                ? $"{b.MinPrice.Value:N0} VNĐ/tháng"
                : $"{b.MinPrice.Value:N0} – {b.MaxPrice.Value:N0} VNĐ/tháng")
            : "Liên hệ";
        sb.AppendLine($"Tình trạng: {b.AvailableRoomsCount}/{b.TotalRooms} phòng trống chưa giữ chỗ | Khoảng giá: {priceRange}");

        var rooms = (b.AvailableRooms ?? [])
            .OrderBy(r => r.IsReserved ? 1 : 0)
            .ThenBy(r => maxBudget.HasValue && r.BasePrice <= maxBudget.Value ? 0 : 1)
            .ThenBy(r => r.BasePrice)
            .Take(5)
            .ToList();

        if (rooms.Count > 0)
        {
            sb.AppendLine("Danh sách phòng tiêu biểu:");
            foreach (var r in rooms)
            {
                var statusNote = r.IsReserved ? "Đã có người giữ chỗ 24h (có thể đăng ký chờ)" : "Còn trống (có thể giữ chỗ 24h)";
                sb.Append($"- Phòng {r.RoomCode} ({r.Name}): {r.BasePrice:N0} VNĐ/tháng, cọc {r.DepositAmount:N0} VNĐ, {r.Area} m², tầng {r.Floor}, tối đa {r.MaxOccupants} người — {statusNote}");
                if (!string.IsNullOrWhiteSpace(r.Amenities))
                    sb.Append($" | Tiện nghi: {r.Amenities}");
                sb.AppendLine();
            }
        }

        return sb.ToString().Trim();
    }

    private sealed class BranchMapEnvelope
    {
        [JsonPropertyName("success")] public bool Success { get; set; }
        [JsonPropertyName("data")] public List<BranchMapItem>? Data { get; set; }
    }

    private sealed class BranchMapItem
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("address")] public string Address { get; set; } = string.Empty;
        [JsonPropertyName("district")] public string District { get; set; } = string.Empty;
        [JsonPropertyName("city")] public string City { get; set; } = string.Empty;
        [JsonPropertyName("landmark")] public string? Landmark { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("totalRooms")] public int TotalRooms { get; set; }
        [JsonPropertyName("availableRoomsCount")] public int AvailableRoomsCount { get; set; }
        [JsonPropertyName("minPrice")] public decimal? MinPrice { get; set; }
        [JsonPropertyName("maxPrice")] public decimal? MaxPrice { get; set; }
        [JsonPropertyName("availableRooms")] public List<PublicRoomItem>? AvailableRooms { get; set; }
    }

    private sealed class PublicRoomItem
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("roomCode")] public string RoomCode { get; set; } = string.Empty;
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("floor")] public int Floor { get; set; }
        [JsonPropertyName("area")] public decimal Area { get; set; }
        [JsonPropertyName("basePrice")] public decimal BasePrice { get; set; }
        [JsonPropertyName("depositAmount")] public decimal DepositAmount { get; set; }
        [JsonPropertyName("maxOccupants")] public int MaxOccupants { get; set; }
        [JsonPropertyName("roomType")] public string RoomType { get; set; } = string.Empty;
        [JsonPropertyName("amenities")] public string? Amenities { get; set; }
        [JsonPropertyName("isReserved")] public bool IsReserved { get; set; }
    }
}
