using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Services;

// Sprint 2 - 3.3: Bộ lọc trạng thái hợp đồng
public static class ContractStatusFilter
{
    // Tên nghiệp vụ trong tài liệu -> trạng thái lưu trong CSDL
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TERMINATED"] = "ENDED"
    };

    // "draft, Active,TERMINATED" -> [DRAFT, ACTIVE, ENDED]; rỗng -> không lọc
    public static List<string> Parse(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return new List<string>();
        return status.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => Aliases.TryGetValue(s, out var mapped) ? mapped : s.ToUpperInvariant())
            .Distinct()
            .ToList();
    }
}

// Sprint 2 - 3.3: Tìm kiếm hợp đồng theo mã HĐ, mã phòng, tên/SĐT/CCCD khách đại diện và người ở ghép.
// Không phân biệt hoa thường và dấu tiếng Việt ("nguyen van thue" khớp "Nguyễn Văn Thuê").
public static class ContractSearch
{
    public const int MaxLength = 100;

    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var trimmed = text.Trim();
        if (trimmed.Length > MaxLength) trimmed = trimmed[..MaxLength];
        var decomposed = trimmed.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                builder.Append(ch);
        }
        // Gộp nhiều khoảng trắng liên tiếp
        return string.Join(' ', builder.ToString().Normalize(NormalizationForm.FormC)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static bool Matches(TenancyContract contract, string normalizedKeyword)
    {
        if (normalizedKeyword.Length == 0) return true;
        return Fields(contract).Any(field => Normalize(field).Contains(normalizedKeyword, StringComparison.Ordinal));
    }

    private static IEnumerable<string?> Fields(TenancyContract contract)
    {
        yield return contract.ContractCode;
        yield return contract.RoomCode;
        if (contract.Tenant != null)
        {
            yield return contract.Tenant.FullName;
            yield return contract.Tenant.PhoneNumber;
            yield return contract.Tenant.IdentityCard;
        }
        foreach (var member in contract.Members.Where(m => m.IsActive))
            yield return member.FullName;
    }
}
