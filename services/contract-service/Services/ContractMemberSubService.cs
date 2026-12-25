using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Services;

public interface IContractMemberSubService
{
    Task<ApiResponse<List<ContractMember>>> GetMembersAsync(long contractId);
    Task<ApiResponse<ContractMember>> AddMemberAsync(long contractId, AddContractMemberDto dto);
    Task<ApiResponse<bool>> RemoveMemberAsync(long contractId, long memberId);
}

public class ContractMemberSubService : IContractMemberSubService
{
    private readonly ContractDbContext _db;

    public ContractMemberSubService(ContractDbContext db) => _db = db;

    public async Task<ApiResponse<ContractMember>> AddMemberAsync(long contractId, AddContractMemberDto dto)
    {
        // Khóa ghi trước khi đếm người để hai lần thêm cùng lúc không vượt sức chứa
        await using var tx = await _db.Database.BeginTransactionAsync();
        var contract = await _db.TenancyContracts
            .Include(c => c.Members)
            .Include(c => c.Tenant)
            .FirstOrDefaultAsync(c => c.Id == contractId);

        if (contract == null)
            return ApiResponse<ContractMember>.Fail("Không tìm thấy hợp đồng", 404);

        if (contract.Status == "ENDED" || contract.Status == "CANCELLED")
            return ApiResponse<ContractMember>.Fail("Không thể thêm người ở ghép vào hợp đồng đã kết thúc", 400);
        if (contract.Status is not ("DRAFT" or "ACTIVE"))
            return ApiResponse<ContractMember>.Fail("Hợp đồng đang chờ đối soát, tạm thời không thể thêm người ở ghép.", 409);
        var identityCard = dto.IdentityCard.Trim();

        // Kiểm tra sức chứa tối đa (1 người ký đại diện + số thành viên ở ghép hiện tại)
        var currentActiveMembers = contract.Members.Count(m => m.IsActive);
        var totalOccupants = 1 + currentActiveMembers;

        if (totalOccupants >= contract.RoomMaxOccupants)
            return ApiResponse<ContractMember>.Fail(
                $"Phòng đã đạt sức chứa tối đa ({contract.RoomMaxOccupants} người), không thể thêm người ở ghép.", 400);

        // Chống trùng CCCD trong cùng phòng
        if (contract.Tenant?.IdentityCard == identityCard ||
            contract.Members.Any(m => m.IsActive && m.IdentityCard == identityCard))
        {
            return ApiResponse<ContractMember>.Fail("Người này đã có tên trong danh sách cư trú của phòng.", 409);
        }

        if (await ResidencyGuard.FindConflictAsync(_db, contract.LandlordId, new[] { identityCard }, contractId) is { } conflict)
            return ApiResponse<ContractMember>.Fail(conflict, 409);

        var member = new ContractMember
        {
            ContractId = contractId,
            FullName = dto.FullName.Trim(),
            IdentityCard = identityCard,
            PhoneNumber = dto.PhoneNumber.Trim(),
            Relationship = string.IsNullOrWhiteSpace(dto.Relationship) ? "Bạn ở ghép" : dto.Relationship.Trim(),
            MoveInDate = DateTime.UtcNow,
            IsActive = true
        };

        _db.ContractMembers.Add(member);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<ContractMember>.Ok(member, $"Đã thêm người ở ghép ({totalOccupants + 1}/{contract.RoomMaxOccupants} người)");
    }

    public async Task<ApiResponse<List<ContractMember>>> GetMembersAsync(long contractId)
    {
        var members = await _db.ContractMembers
            .Where(m => m.ContractId == contractId && m.IsActive && !m.IsDeleted)
            .ToListAsync();
        return ApiResponse<List<ContractMember>>.Ok(members);
    }

    public async Task<ApiResponse<bool>> RemoveMemberAsync(long contractId, long memberId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var member = await _db.ContractMembers
            .FirstOrDefaultAsync(m => m.Id == memberId && m.ContractId == contractId);

        if (member == null)
            return ApiResponse<bool>.Fail("Không tìm thấy thành viên ở ghép", 404);

        // Hợp đồng đã kết thúc là hồ sơ lưu, không được sửa danh sách người đã ở
        var status = await _db.TenancyContracts.Where(c => c.Id == contractId).Select(c => c.Status).FirstOrDefaultAsync();
        if (status is not ("DRAFT" or "ACTIVE"))
            return ApiResponse<bool>.Fail("Chỉ xóa được người ở ghép khi hợp đồng còn nháp hoặc đang hiệu lực.", 409);
        if (status == "DRAFT" && await _db.DepositReceipts.AnyAsync(r => r.MemberId == memberId))
            return ApiResponse<bool>.Fail("Người này đã đóng tiền cọc. Hãy hoàn lại cọc và hủy phiếu thu trước khi xóa.", 409);

        member.IsActive = false;
        member.IsDeleted = true;
        member.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<bool>.Ok(true, "Đã xóa thành viên khỏi danh sách ở ghép");
    }
}


