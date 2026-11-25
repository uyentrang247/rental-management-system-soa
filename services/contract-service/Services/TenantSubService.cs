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
        var exists = await _db.TenantProfiles
            .AnyAsync(t => t.LandlordId == dto.LandlordId && t.IdentityCard == dto.IdentityCard);
        if (exists)
            return ApiResponse<TenantProfile>.Fail("Số CCCD này đã tồn tại trong danh sách khách thuê.", 409);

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
        return ApiResponse<TenantProfile>.Ok(tenant, "Thêm hồ sơ khách thuê thành công");
    }

    public async Task<ApiResponse<TenantProfile>> UpdateAsync(long id, CreateTenantDto dto)
    {
        var tenant = await _db.TenantProfiles.FindAsync(id);
        if (tenant == null) return ApiResponse<TenantProfile>.Fail("Không tìm thấy hồ sơ khách thuê", 404);

        tenant.FullName = dto.FullName.Trim();
        tenant.PhoneNumber = dto.PhoneNumber.Trim();
        tenant.Email = dto.Email?.Trim();
        tenant.DateOfBirth = dto.DateOfBirth;
        tenant.Hometown = dto.Hometown?.Trim();
        tenant.TemporaryResidenceUrl = dto.TemporaryResidenceUrl;
        tenant.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return ApiResponse<TenantProfile>.Ok(tenant, "Cập nhật hồ sơ khách thuê thành công");
    }
}