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
        var contract = await _db.TenancyContracts
            .Include(c => c.Members)
            .Include(c => c.Tenant)
            .FirstOrDefaultAsync(c => c.Id == contractId);

        if (contract == null)
            return ApiResponse<ContractMember>.Fail("Không tìm thấy hợp đồng", 404);

        if (contract.Status == "ENDED" || contract.Status == "CANCELLED")
            return ApiResponse<ContractMember>.Fail("Không thể thêm người ở ghép vào hợp đồng đã kết thúc", 400);

        // Kiểm tra sức chứa tối đa (1 người ký đại diện + số thành viên ở ghép hiện tại)
        var currentActiveMembers = contract.Members.Count(m => m.IsActive);
        var totalOccupants = 1 + currentActiveMembers;

        if (totalOccupants >= contract.RoomMaxOccupants)
            return ApiResponse<ContractMember>.Fail(
                $"Phòng đã đạt sức chứa tối đa ({contract.RoomMaxOccupants} người), không thể thêm người ở ghép.", 400);

        // Chống trùng CCCD trong cùng phòng
        if (contract.Tenant?.IdentityCard == dto.IdentityCard ||
            contract.Members.Any(m => m.IsActive && m.IdentityCard == dto.IdentityCard))
        {
            return ApiResponse<ContractMember>.Fail("Người này đã có tên trong danh sách cư trú của phòng.", 409);
        }

        var member = new ContractMember
        {
            ContractId = contractId,
            FullName = dto.FullName.Trim(),
            IdentityCard = dto.IdentityCard.Trim(),
            PhoneNumber = dto.PhoneNumber.Trim(),
            Relationship = dto.Relationship,
            MoveInDate = DateTime.UtcNow,
            IsActive = true
        };

        _db.ContractMembers.Add(member);
        await _db.SaveChangesAsync();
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
        var member = await _db.ContractMembers
            .FirstOrDefaultAsync(m => m.Id == memberId && m.ContractId == contractId);

        if (member == null)
            return ApiResponse<bool>.Fail("Không tìm thấy thành viên ở ghép", 404);

        member.IsActive = false;
        member.IsDeleted = true;
        member.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return ApiResponse<bool>.Ok(true, "Đã xóa thành viên khỏi danh sách ở ghép");
    }
}


