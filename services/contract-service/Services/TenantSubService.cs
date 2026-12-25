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

public interface ITenantSubService
{
    Task<ApiResponse<List<TenantProfile>>> GetAllAsync(long landlordId, string? keyword);
    Task<ApiResponse<TenantProfile>> CreateAsync(CreateTenantDto dto);
    Task<ApiResponse<TenantProfile>> UpdateAsync(long id, CreateTenantDto dto);
    Task<ApiResponse<bool>> DeleteAsync(long id);
}

public class TenantSubService : ITenantSubService
{
    private readonly ContractDbContext _db;

    public TenantSubService(ContractDbContext db) => _db = db;

    public async Task<ApiResponse<List<TenantProfile>>> GetAllAsync(long landlordId, string? keyword)
    {
        var query = _db.TenantProfiles.Where(t => t.LandlordId == landlordId);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            keyword = keyword.Trim().ToLower();
            query = query.Where(t => t.FullName.ToLower().Contains(keyword)
                                  || t.IdentityCard.Contains(keyword)
                                  || t.PhoneNumber.Contains(keyword));
        }
        var list = await query.OrderByDescending(t => t.CreatedAt).ToListAsync();
        return ApiResponse<List<TenantProfile>>.Ok(list);
    }

    public async Task<ApiResponse<TenantProfile>> CreateAsync(CreateTenantDto dto)
    {
        if (LeasePolicy.CheckBirthDate(dto.DateOfBirth) is { } birthError)
            return ApiResponse<TenantProfile>.Fail(birthError, 400);

        // Khóa ghi trước khi kiểm tra trùng để hai lần bấm lưu cùng lúc không tạo hai hồ sơ
        await using var tx = await _db.Database.BeginTransactionAsync();
        if (await FindDuplicateAsync(dto.LandlordId, dto.IdentityCard, dto.PhoneNumber, null) is { } duplicate)
            return ApiResponse<TenantProfile>.Fail(duplicate, 409);

        var tenant = new TenantProfile
        {
            LandlordId = dto.LandlordId,
            FullName = dto.FullName.Trim(),
            IdentityCard = dto.IdentityCard.Trim(),
            PhoneNumber = dto.PhoneNumber.Trim(),
            Email = dto.Email?.Trim(),
            DateOfBirth = dto.DateOfBirth,
            Hometown = dto.Hometown?.Trim(),
            TemporaryResidenceUrl = dto.TemporaryResidenceUrl
        };

        _db.TenantProfiles.Add(tenant);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<TenantProfile>.Ok(tenant, "Thêm hồ sơ khách thuê thành công");
    }

    public async Task<ApiResponse<TenantProfile>> UpdateAsync(long id, CreateTenantDto dto)
    {
        var tenant = await _db.TenantProfiles.FindAsync(id);
        if (tenant == null) return ApiResponse<TenantProfile>.Fail("Không tìm thấy hồ sơ khách thuê", 404);
        if (LeasePolicy.CheckBirthDate(dto.DateOfBirth) is { } birthError)
            return ApiResponse<TenantProfile>.Fail(birthError, 400);

        await using var tx = await _db.Database.BeginTransactionAsync();
        // CCCD đã in trên hợp đồng thì không được đổi; chưa có hợp đồng thì cho sửa vì có thể nhập nhầm
        var identityCard = dto.IdentityCard.Trim();
        if (identityCard != tenant.IdentityCard && await HasContractAsync(id))
            return ApiResponse<TenantProfile>.Fail("Khách đã có hợp đồng, không được đổi số CCCD.", 409);
        if (await FindDuplicateAsync(tenant.LandlordId, identityCard, dto.PhoneNumber, id) is { } duplicate)
            return ApiResponse<TenantProfile>.Fail(duplicate, 409);
        tenant.IdentityCard = identityCard;

        tenant.FullName = dto.FullName.Trim();
        tenant.PhoneNumber = dto.PhoneNumber.Trim();
        tenant.Email = dto.Email?.Trim();
        tenant.DateOfBirth = dto.DateOfBirth;
        tenant.Hometown = dto.Hometown?.Trim();
        tenant.TemporaryResidenceUrl = dto.TemporaryResidenceUrl;
        tenant.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<TenantProfile>.Ok(tenant, "Cập nhật hồ sơ khách thuê thành công");
    }

    // Chỉ xóa hồ sơ nhập nhầm; khách đã có hợp đồng thì phải giữ hồ sơ để tra cứu
    public async Task<ApiResponse<bool>> DeleteAsync(long id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var tenant = await _db.TenantProfiles.FindAsync(id);
        if (tenant == null) return ApiResponse<bool>.Fail("Không tìm thấy hồ sơ khách thuê", 404);
        if (await HasContractAsync(id))
            return ApiResponse<bool>.Fail("Khách đã có hợp đồng nên không thể xóa hồ sơ.", 409);
        _db.TenantProfiles.Remove(tenant);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<bool>.Ok(true, "Đã xóa hồ sơ khách thuê.");
    }

    private Task<bool> HasContractAsync(long tenantId) =>
        _db.TenancyContracts.IgnoreQueryFilters().AnyAsync(c => c.TenantId == tenantId);

    // SĐT là tài khoản đăng nhập của khách nên hai khách không được dùng chung
    private async Task<string?> FindDuplicateAsync(long landlordId, string identityCard, string phone, long? exceptId)
    {
        identityCard = identityCard.Trim();
        phone = phone.Trim();
        var others = _db.TenantProfiles.IgnoreQueryFilters().Where(t => t.LandlordId == landlordId && t.Id != (exceptId ?? 0));
        if (await others.AnyAsync(t => t.IdentityCard == identityCard))
            return "Số CCCD này đã tồn tại trong danh sách khách thuê.";
        return await others.AnyAsync(t => !t.IsDeleted && t.PhoneNumber == phone)
            ? "Số điện thoại này đã được dùng cho khách thuê khác." : null;
    }
}