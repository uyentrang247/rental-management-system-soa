using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Services;

public interface IDepositSubService
{
    Task<ApiResponse<DepositSummaryDto>> GetSummaryAsync(long contractId);
    Task<ApiResponse<DepositSummaryDto>> AddReceiptAsync(long contractId, CreateDepositReceiptDto dto, long recordedBy);
    Task<ApiResponse<DepositSummaryDto>> RemoveReceiptAsync(long contractId, long receiptId);
}

// Thu tiền cọc theo từng người ở: tổng đã thu phải đủ thì hợp đồng mới được kích hoạt
public class DepositSubService : IDepositSubService
{
    private readonly ContractDbContext _db;

    public DepositSubService(ContractDbContext db) => _db = db;

    // SQLite không SUM được decimal nên cộng ở phía ứng dụng
    public static async Task<decimal> CollectedAsync(ContractDbContext db, long contractId) =>
        (await db.DepositReceipts.Where(r => r.ContractId == contractId).Select(r => r.Amount).ToListAsync()).Sum();

    // Tiền cọc chủ trọ đang giữ thật: gia hạn tăng giá có thể nâng mức cọc nhưng khách chưa đóng phần bù.
    // Hợp đồng cũ không có phiếu thu nào thì coi như đã giữ đủ mức cọc trên hợp đồng.
    public static async Task<decimal> HeldAsync(ContractDbContext db, TenancyContract contract)
    {
        var collected = await CollectedAsync(db, contract.Id);
        return collected > 0 ? Math.Min(collected, contract.DepositAmount) : contract.DepositAmount;
    }

    public async Task<ApiResponse<DepositSummaryDto>> GetSummaryAsync(long contractId)
    {
        var contract = await LoadAsync(contractId);
        return contract == null
            ? ApiResponse<DepositSummaryDto>.Fail("Không tìm thấy hợp đồng", 404)
            : ApiResponse<DepositSummaryDto>.Ok(await SummarizeAsync(contract));
    }

    public async Task<ApiResponse<DepositSummaryDto>> AddReceiptAsync(long contractId, CreateDepositReceiptDto dto, long recordedBy)
    {
        // Khóa ghi trước khi đọc tổng đã thu để hai phiếu đồng thời không vượt quá tiền cọc
        await using var tx = await _db.Database.BeginTransactionAsync();
        var contract = await LoadAsync(contractId);
        if (contract == null) return ApiResponse<DepositSummaryDto>.Fail("Không tìm thấy hợp đồng", 404);
        if (contract.Status is not ("DRAFT" or "ACTIVE"))
            return ApiResponse<DepositSummaryDto>.Fail("Chỉ thu cọc cho hợp đồng nháp hoặc đang hiệu lực.", 409);

        var payer = contract.Tenant?.FullName ?? "Người đại diện";
        if (dto.MemberId.HasValue)
        {
            var member = contract.Members.FirstOrDefault(m => m.Id == dto.MemberId.Value);
            if (member == null) return ApiResponse<DepositSummaryDto>.Fail("Người đóng cọc không có trong danh sách ở cùng phòng.", 400);
            payer = member.FullName;
        }

        var remaining = contract.DepositAmount - await CollectedAsync(_db, contractId);
        if (dto.Amount > remaining)
            return ApiResponse<DepositSummaryDto>.Fail(remaining <= 0
                ? "Hợp đồng đã thu đủ tiền cọc."
                : $"Số tiền vượt quá phần cọc còn thiếu ({remaining:N0} đ).", 400);

        // Cho phép số lẻ/nhỏ khi đó đúng là phần còn thiếu, nếu không hợp đồng sẽ không bao giờ đủ cọc
        if (dto.Amount != remaining && (dto.Amount < LeasePolicy.MinReceiptAmount || !LeasePolicy.IsWholeMoney(dto.Amount)))
            return ApiResponse<DepositSummaryDto>.Fail($"Mỗi lần thu cọc phải từ {LeasePolicy.MinReceiptAmount:N0} đ và chẵn đồng.", 400);

        _db.DepositReceipts.Add(new DepositReceipt
        {
            ContractId = contractId, MemberId = dto.MemberId, PayerName = payer, Amount = dto.Amount,
            Method = dto.Method, PaidAt = DateTime.UtcNow, RecordedByUserId = recordedBy,
            Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim()
        });
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        var summary = await SummarizeAsync(contract);
        return ApiResponse<DepositSummaryDto>.Ok(summary, summary.IsFullyCollected
            ? $"Đã thu {dto.Amount:N0} đ từ {payer}. Hợp đồng đã đủ tiền cọc."
            : $"Đã thu {dto.Amount:N0} đ từ {payer}. Còn thiếu {summary.RemainingAmount:N0} đ.");
    }

    // Chỉ xóa phiếu ghi nhầm/hoàn lại cọc khi hợp đồng còn nháp; đã kích hoạt thì cọc được quyết toán khi thanh lý
    public async Task<ApiResponse<DepositSummaryDto>> RemoveReceiptAsync(long contractId, long receiptId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var contract = await LoadAsync(contractId);
        if (contract == null) return ApiResponse<DepositSummaryDto>.Fail("Không tìm thấy hợp đồng", 404);
        if (contract.Status != "DRAFT")
            return ApiResponse<DepositSummaryDto>.Fail("Hợp đồng không còn là bản nháp, không thể hủy phiếu thu cọc.", 409);
        var receipt = await _db.DepositReceipts.FirstOrDefaultAsync(r => r.Id == receiptId && r.ContractId == contractId);
        if (receipt == null) return ApiResponse<DepositSummaryDto>.Fail("Không tìm thấy phiếu thu cọc", 404);

        receipt.IsDeleted = true;
        receipt.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<DepositSummaryDto>.Ok(await SummarizeAsync(contract), $"Đã hủy phiếu thu {receipt.Amount:N0} đ của {receipt.PayerName}.");
    }

    private Task<TenancyContract?> LoadAsync(long id) => _db.TenancyContracts.AsNoTracking()
        .Include(c => c.Tenant)
        .Include(c => c.Members.Where(m => m.IsActive))
        .FirstOrDefaultAsync(c => c.Id == id);

    private async Task<DepositSummaryDto> SummarizeAsync(TenancyContract contract)
    {
        var receipts = await _db.DepositReceipts.AsNoTracking()
            .Where(r => r.ContractId == contract.Id).OrderBy(r => r.PaidAt).ThenBy(r => r.Id).ToListAsync();
        var collected = receipts.Sum(r => r.Amount);
        var people = new List<(long? Id, string Name)> { (null, contract.Tenant?.FullName ?? "Người đại diện") };
        people.AddRange(contract.Members.OrderBy(m => m.Id).Select(m => ((long?)m.Id, m.FullName)));
        var share = Math.Ceiling(contract.DepositAmount / people.Count);

        return new DepositSummaryDto
        {
            RequiredAmount = contract.DepositAmount,
            CollectedAmount = collected,
            RemainingAmount = Math.Max(0, contract.DepositAmount - collected),
            IsFullyCollected = collected >= contract.DepositAmount,
            Shares = people.Select(p => new DepositShareDto
            {
                MemberId = p.Id, FullName = p.Name, SuggestedAmount = share,
                PaidAmount = receipts.Where(r => r.MemberId == p.Id).Sum(r => r.Amount)
            }).ToList(),
            Receipts = receipts.Select(r => new DepositReceiptDto
            {
                Id = r.Id, MemberId = r.MemberId, PayerName = r.PayerName, Amount = r.Amount,
                Method = r.Method, PaidAt = r.PaidAt, Note = r.Note
            }).ToList()
        };
    }
}
