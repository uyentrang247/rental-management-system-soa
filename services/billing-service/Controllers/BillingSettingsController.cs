using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;

namespace RentalManagement.Services.Billing.Controllers;

[ApiController]
[Route("api/billing/pricing")]
[Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
public class BillingSettingsController : ControllerBase
{
    private readonly BillingDbContext _db;

    public BillingSettingsController(BillingDbContext db)
    {
        _db = db;
    }

    private (long UserId, string Role) GetActor()
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var role = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        return (userId, role);
    }

    [HttpGet]
    public async Task<IActionResult> GetMine()
    {
        var (userId, role) = GetActor();
        if (role == UserRoles.Landlord && userId > 0)
        {
            var entity = await _db.LandlordBillingSettings.AsNoTracking()
                .FirstOrDefaultAsync(s => !s.IsDeleted && s.LandlordId == userId);

            if (entity != null)
            {
                return Ok(ApiResponse<LandlordBillingSettingsDto>.Ok(new LandlordBillingSettingsDto
                {
                    LandlordId = entity.LandlordId,
                    ElectricityUnitPrice = entity.ElectricityUnitPrice,
                    WaterUnitPrice = entity.WaterUnitPrice,
                    DefaultServiceCharge = entity.DefaultServiceCharge,
                    IsDefaultFallback = false
                }));
            }
        }

        return Ok(ApiResponse<LandlordBillingSettingsDto>.Ok(new LandlordBillingSettingsDto
        {
            LandlordId = userId,
            ElectricityUnitPrice = 3500m,
            WaterUnitPrice = 15000m,
            DefaultServiceCharge = 100000m,
            IsDefaultFallback = true
        }, "Đang dùng biểu giá mặc định hệ thống."));
    }

    [HttpPut]
    [Authorize(Roles = UserRoles.Landlord)]
    public async Task<IActionResult> UpsertMine([FromBody] UpsertBillingSettingsRequest request)
    {
        var (landlordId, _) = GetActor();
        if (landlordId <= 0)
            return Unauthorized(ApiResponse<object>.Fail("Không xác định được tài khoản chủ trọ.", 401));

        var entity = await _db.LandlordBillingSettings
            .FirstOrDefaultAsync(s => !s.IsDeleted && s.LandlordId == landlordId);

        if (entity == null)
        {
            entity = new LandlordBillingSettings
            {
                LandlordId = landlordId,
                ElectricityUnitPrice = request.ElectricityUnitPrice,
                WaterUnitPrice = request.WaterUnitPrice,
                DefaultServiceCharge = request.DefaultServiceCharge,
                CreatedAt = DateTime.UtcNow
            };
            _db.LandlordBillingSettings.Add(entity);
        }
        else
        {
            entity.ElectricityUnitPrice = request.ElectricityUnitPrice;
            entity.WaterUnitPrice = request.WaterUnitPrice;
            entity.DefaultServiceCharge = request.DefaultServiceCharge;
            entity.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();

        return Ok(ApiResponse<LandlordBillingSettingsDto>.Ok(new LandlordBillingSettingsDto
        {
            LandlordId = entity.LandlordId,
            ElectricityUnitPrice = entity.ElectricityUnitPrice,
            WaterUnitPrice = entity.WaterUnitPrice,
            DefaultServiceCharge = entity.DefaultServiceCharge,
            IsDefaultFallback = false
        }, "Đã lưu biểu giá điện, nước và dịch vụ mặc định của bạn."));
    }
}
