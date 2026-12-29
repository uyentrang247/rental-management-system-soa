using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

public interface IRoomCatalogClient
{
    Task<List<RetrievedChunk>> GetRelevantRoomChunksAsync(string query, int maxBranches = 4, CancellationToken cancellationToken = default);
}

/// <summary>
/// Gọi Room Service (/api/branches/map) lấy danh sách khu trọ & phòng trống theo thời gian thực
/// để đưa vào ngữ cảnh RAG đa nguồn cho Khách vãng lai (Guest).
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
            if (!resp.IsSuccessStatusCode) return [];

            var body = await resp.Content.ReadFromJsonAsync<BranchMapEnvelope>(cancellationToken: cancellationToken);
            if (body?.Success != true || body.Data is not { Count: > 0 } branches) return [];

            var normQuery = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(query));
            var maxBudget = TryExtractBudgetVnd(normQuery);
            var tokens = normQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 2)
                .ToHashSet(StringComparer.Ordinal);

            return branches
                .Select(b => (Branch: b, Score: ScoreBranch(b, normQuery, tokens, maxBudget)))
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Branch.AvailableRoomsCount)
                .ThenBy(x => x.Branch.MinPrice ?? decimal.MaxValue)
                .Take(Math.Clamp(maxBranches, 1, 8))
                .Select((x, idx) => ToRetrievedChunk(x.Branch, x.Score, maxBudget, -1000L - idx))
                .ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException)
        {
            logger.LogWarning("Không thể tải danh mục phòng từ Room Service ({ErrorType}).", ex.GetType().Name);
            return [];
        }
    }

    public static decimal? TryExtractBudgetVnd(string normalizedQuery)
    {
        var match = BudgetMillionRegex.Match(normalizedQuery);
        if (!match.Success) return null;
        var raw = match.Groups[1].Value.Replace(',', '.');
        return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var m) && m is > 0 and <= 50
            ? m * 1_000_000m
            : null;
    }

    private static double ScoreBranch(BranchMapItem b, string normQuery, HashSet<string> tokens, decimal? maxBudget)
    {
        double score = b.AvailableRoomsCount > 0 ? 0.35 : 0.05;
        var searchable = TextChunker.NormalizeVietnamese(
            $"{b.Name} {b.Address} {b.District} {b.Landmark} {string.Join(' ', (b.AvailableRooms ?? []).Select(r => $"{r.RoomCode} {r.Name} {r.Amenities}"))}");

        if (tokens.Count > 0)
            score += Math.Min(1.2, (double)tokens.Count(t => searchable.Contains(t, StringComparison.Ordinal)) / tokens.Count * 1.2);

        if (maxBudget.HasValue)
        {
            var matchCount = (b.AvailableRooms ?? []).Count(r => !r.IsReserved && r.BasePrice <= maxBudget.Value);
            score += matchCount > 0 ? 1.0 + Math.Min(0.5, matchCount * 0.1) : (b.MinPrice > maxBudget.Value ? -0.4 : 0);
        }

        if ((normQuery.Contains("gia re", StringComparison.Ordinal) || normQuery.Contains("re nhat", StringComparison.Ordinal))
            && b.MinPrice <= 2_500_000m)
            score += 0.6;

        return score;
    }

    private static RetrievedChunk ToRetrievedChunk(BranchMapItem b, double score, decimal? maxBudget, long id)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Khu trọ: {b.Name} | Địa chỉ: {b.Address}{(string.IsNullOrWhiteSpace(b.District) ? "" : $", {b.District}")}{(string.IsNullOrWhiteSpace(b.Landmark) ? "" : $" | Gần: {b.Landmark}")}");

        var priceRange = b.MinPrice.HasValue && b.MaxPrice.HasValue
            ? (b.MinPrice == b.MaxPrice ? $"{b.MinPrice:N0} VNĐ/tháng" : $"{b.MinPrice:N0} – {b.MaxPrice:N0} VNĐ/tháng")
            : "Liên hệ";
        sb.AppendLine($"Tình trạng: {b.AvailableRoomsCount}/{b.TotalRooms} phòng trống | Khoảng giá: {priceRange}");

        var rooms = (b.AvailableRooms ?? [])
            .OrderBy(r => r.IsReserved ? 1 : 0)
            .ThenBy(r => maxBudget.HasValue && r.BasePrice <= maxBudget.Value ? 0 : 1)
            .ThenBy(r => r.BasePrice)
            .Take(5);

        foreach (var r in rooms)
        {
            var state = r.IsReserved ? "Đã có người giữ chỗ 24h (đăng ký chờ)" : "Còn trống (giữ chỗ 24h)";
            var amenities = string.IsNullOrWhiteSpace(r.Amenities) ? "" : $" | Tiện nghi: {r.Amenities}";
            sb.AppendLine($"- Phòng {r.RoomCode} ({r.Name}): {r.BasePrice:N0} VNĐ/tháng, cọc {r.DepositAmount:N0} VNĐ, {r.Area} m², tầng {r.Floor}, tối đa {r.MaxOccupants} người — {state}{amenities}");
        }

        var content = sb.ToString().Trim();
        var chunk = new KnowledgeChunk(
            id, $"live-branch-{b.Id}", 0, 0, b.Id, "LIVE_ROOM_CATALOG",
            "Dữ liệu Phòng trống & Chi nhánh trực tiếp (Room Service)", "room-service:/api/branches/map",
            $"{b.Name} · {b.Address}", null, null, 0, content, TextChunker.NormalizeVietnamese(content),
            content, content.Length / 4, string.Empty, 0, null, true);

        var rankScore = Math.Max(0.05, score);
        return new RetrievedChunk(chunk, rankScore, score, 0, rankScore, null, null);
    }

    private sealed record BranchMapEnvelope(bool Success, List<BranchMapItem>? Data);
    private sealed record BranchMapItem(
        long Id, string Name, string Address, string District, string? Landmark,
        int TotalRooms, int AvailableRoomsCount, decimal? MinPrice, decimal? MaxPrice, List<PublicRoomItem>? AvailableRooms);
    private sealed record PublicRoomItem(
        long Id, string RoomCode, string Name, int Floor, decimal Area,
        decimal BasePrice, decimal DepositAmount, int MaxOccupants, string? Amenities, bool IsReserved);
}
