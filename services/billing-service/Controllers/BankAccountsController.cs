using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;

namespace RentalManagement.Services.Billing.Controllers;

[ApiController]
[Route("api/billing/bank-account")]
[Authorize(Roles = UserRoles.Landlord)]
public class BankAccountsController : ControllerBase
{
    private static readonly Dictionary<string, string> KnownBankBins = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MB"] = "970422",
        ["VCB"] = "970436",
        ["BIDV"] = "970418",
        ["ICB"] = "970415",
        ["TCB"] = "970407",
        ["ACB"] = "970416",
        ["VPB"] = "970432",
        ["TPB"] = "970423",
        ["STB"] = "970403",
        ["VIB"] = "970441",
        ["SHB"] = "970443",
        ["AGR"] = "970405"
    };

    private readonly BillingDbContext _db;
    private readonly IConfiguration _config;

    public BankAccountsController(BillingDbContext db, IConfiguration config)
    {
        _db = db;
        _config = config;
    }

    private long CurrentLandlordId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> GetMine()
    {
        var landlordId = CurrentLandlordId;
        var entity = await _db.LandlordBankAccounts.AsNoTracking()
            .FirstOrDefaultAsync(b => !b.IsDeleted && b.LandlordId == landlordId);

        if (entity == null)
        {
            return Ok(ApiResponse<LandlordBankAccountDto>.Ok(new LandlordBankAccountDto
            {
                LandlordId = landlordId,
                BankId = _config["VietQr:BankId"] ?? "MB",
                BankBin = _config["VietQr:BankBin"] ?? "970422",
                AccountNo = _config["VietQr:AccountNo"] ?? string.Empty,
                AccountName = _config["VietQr:AccountName"] ?? string.Empty,
                IsDefaultFallback = true
            }, "Chưa cấu hình STK riêng, đang dùng cấu hình mặc định."));
        }

        return Ok(ApiResponse<LandlordBankAccountDto>.Ok(new LandlordBankAccountDto
        {
            LandlordId = entity.LandlordId,
            BankId = entity.BankId,
            BankBin = entity.BankBin,
            AccountNo = entity.AccountNo,
            AccountName = entity.AccountName,
            IsDefaultFallback = false
        }));
    }

    [HttpPut]
    public async Task<IActionResult> UpsertMine([FromBody] UpsertBankAccountRequest request)
    {
        var landlordId = CurrentLandlordId;
        var bankId = request.BankId.Trim().ToUpperInvariant();
        var bankBin = !string.IsNullOrWhiteSpace(request.BankBin)
            ? request.BankBin.Trim()
            : (KnownBankBins.TryGetValue(bankId, out var knownBin) ? knownBin : "970422");

        var entity = await _db.LandlordBankAccounts
            .FirstOrDefaultAsync(b => !b.IsDeleted && b.LandlordId == landlordId);

        if (entity == null)
        {
            entity = new LandlordBankAccount
            {
                LandlordId = landlordId,
                BankId = bankId,
                BankBin = bankBin,
                AccountNo = request.AccountNo.Trim(),
                AccountName = request.AccountName.Trim().ToUpperInvariant(),
                CreatedAt = DateTime.UtcNow
            };
            _db.LandlordBankAccounts.Add(entity);
        }
        else
        {
            entity.BankId = bankId;
            entity.BankBin = bankBin;
            entity.AccountNo = request.AccountNo.Trim();
            entity.AccountName = request.AccountName.Trim().ToUpperInvariant();
            entity.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();

        return Ok(ApiResponse<LandlordBankAccountDto>.Ok(new LandlordBankAccountDto
        {
            LandlordId = entity.LandlordId,
            BankId = entity.BankId,
            BankBin = entity.BankBin,
            AccountNo = entity.AccountNo,
            AccountName = entity.AccountName,
            IsDefaultFallback = false
        }, "Đã lưu tài khoản ngân hàng nhận VietQR của bạn."));
    }
}