using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RentalManagement.Services.Billing.Services;

public interface IInvoiceService
{
    Task<ApiResponse<InvoiceDto>> GenerateMonthlyInvoiceAsync(GenerateInvoiceRequest request);
    Task<ApiResponse<BatchGenerateInvoiceResultDto>> GenerateBatchInvoicesAsync(BatchGenerateInvoiceRequest request);
    Task<ApiResponse<InvoiceDto>> UpdateInvoiceAsync(long id, UpdateInvoiceRequest request);
    Task<ApiResponse<bool>> DeleteInvoiceAsync(long id);
    Task<ApiResponse<List<InvoiceDto>>> GetInvoicesAsync(long? currentUserId, string role, int? month = null, int? year = null, string? status = null);
    Task<ApiResponse<InvoiceDto>> GetInvoiceByIdAsync(long id, long? currentUserId, string role);
    Task<ApiResponse<bool>> HasUnpaidInvoicesAsync(long roomId);
}

public class InvoiceService : IInvoiceService
{
    private readonly BillingDbContext _db;
    private readonly IVietQrService _vietQrService;
    private readonly IExternalServiceClient _externalClient;
    private readonly BillingRoomAccess? _access;

    public InvoiceService(BillingDbContext db, IVietQrService vietQrService, IExternalServiceClient externalClient, BillingRoomAccess? access = null)
    {
        _db = db;
        _vietQrService = vietQrService;
        _externalClient = externalClient;
        _access = access;
    }

    public async Task<ApiResponse<InvoiceDto>> GenerateMonthlyInvoiceAsync(GenerateInvoiceRequest request)
    {
        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null && !allowed.Contains(request.RoomId))
            return ApiResponse<InvoiceDto>.Fail("Không có quyền truy cập phòng hoặc chưa xác minh được quyền.", 403);
        var existingInvoice = await _db.Invoices.AnyAsync(i =>
            !i.IsDeleted &&
            i.RoomId == request.RoomId &&
            i.BillingMonth == request.BillingMonth &&
            i.BillingYear == request.BillingYear);

        if (existingInvoice)
            return ApiResponse<InvoiceDto>.Fail($"Hóa đơn kỳ {request.BillingMonth}/{request.BillingYear} của phòng này đã tồn tại.", 409);

        var meter = await _db.MeterReadings.FirstOrDefaultAsync(m =>
            !m.IsDeleted &&
            m.RoomId == request.RoomId &&
            m.BillingMonth == request.BillingMonth &&
            m.BillingYear == request.BillingYear);

        if (meter == null)
            return ApiResponse<InvoiceDto>.Fail($"Chưa ghi chỉ số điện nước kỳ {request.BillingMonth}/{request.BillingYear} cho phòng này.", 400);

        var snapshot = await _externalClient.GetRoomContractSnapshotAsync(request, meter.RoomCode);
        // UC-02: Chỉ lập hóa đơn cho phòng đang có hợp đồng ACTIVE (đang có người ở)
        if (!snapshot.ContractServiceReachable)
            return ApiResponse<InvoiceDto>.Fail("Chưa thể xác minh hợp đồng với dịch vụ Contract. Vui lòng thử lại, hóa đơn chưa được tạo.", 503);
        if (!snapshot.HasActiveContract)
            return ApiResponse<InvoiceDto>.Fail($"Phòng {meter.RoomCode} hiện không có hợp đồng đang hiệu lực (ACTIVE), không thể lập hóa đơn.", 400);

        var elecUsed = meter.ElectricityNew - meter.ElectricityOld;
        var waterUsed = meter.WaterNew - meter.WaterOld;

        var roomCharge = snapshot.MonthlyRent;
        var electricityCharge = elecUsed * snapshot.ElectricityUnitPrice;
        var waterCharge = waterUsed * snapshot.WaterUnitPrice;
        var serviceCharge = request.ServiceCharge;
        var totalAmount = roomCharge + electricityCharge + waterCharge + serviceCharge;

        var countInMonth = await _db.Invoices.CountAsync(i =>
            i.BillingYear == request.BillingYear && i.BillingMonth == request.BillingMonth);
        var invoiceCode = $"INV-{request.BillingYear}{request.BillingMonth:D2}-{(countInMonth + 1):D3}";

        var qrResult = _vietQrService.GenerateDynamicQr(invoiceCode, totalAmount);

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var invoice = new Invoice
            {
                InvoiceCode = invoiceCode,
                ContractId = snapshot.ContractId,
                RoomId = snapshot.RoomId,
                RoomCode = snapshot.RoomCode,
                TenantName = snapshot.TenantName,
                TenantUserId = snapshot.TenantUserId,
                BillingMonth = request.BillingMonth,
                BillingYear = request.BillingYear,
                RoomCharge = roomCharge,
                ElectricityCharge = electricityCharge,
                WaterCharge = waterCharge,
                ServiceCharge = serviceCharge,
                TotalAmount = totalAmount,
                PaidAmount = 0m,
                DueDate = DateTime.UtcNow.AddDays(5),
                Status = InvoiceStatuses.Issued,
                VietQrPayload = qrResult.Payload,
                Notes = request.Notes,
                CreatedAt = DateTime.UtcNow
            };

            _db.Invoices.Add(invoice);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return ApiResponse<InvoiceDto>.Ok(MapToDto(invoice), "Phát hành hóa đơn và tạo mã VietQR thành công.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return ApiResponse<InvoiceDto>.Fail($"Lỗi khi phát hành hóa đơn: {ex.Message}", 500);
        }
    }

    public async Task<ApiResponse<BatchGenerateInvoiceResultDto>> GenerateBatchInvoicesAsync(BatchGenerateInvoiceRequest request)
    {
        var meters = await _db.MeterReadings
            .Where(m => !m.IsDeleted && m.BillingMonth == request.BillingMonth && m.BillingYear == request.BillingYear)
            .OrderBy(m => m.RoomCode)
            .ToListAsync();

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null) meters = meters.Where(m => allowed.Contains(m.RoomId)).ToList();

        if (!meters.Any())
            return ApiResponse<BatchGenerateInvoiceResultDto>.Fail(
                $"Chưa có phòng nào chốt chỉ số điện nước kỳ {request.BillingMonth}/{request.BillingYear}.", 400);

        var existingRoomIds = await _db.Invoices
            .Where(i => !i.IsDeleted && i.BillingMonth == request.BillingMonth && i.BillingYear == request.BillingYear)
            .Select(i => i.RoomId)
            .ToListAsync();

        var existingSet = existingRoomIds.ToHashSet();
        var result = new BatchGenerateInvoiceResultDto();

        foreach (var meter in meters)
        {
            if (existingSet.Contains(meter.RoomId))
            {
                result.SkippedCount++;
                continue;
            }

            // Để TenantName = null và MonthlyRent = null để tự kéo đúng tên khách & giá phòng từ Hợp đồng ACTIVE của Yến
            var singleReq = new GenerateInvoiceRequest
            {
                RoomId = meter.RoomId,
                RoomCode = meter.RoomCode,
                TenantName = null,
                BillingMonth = request.BillingMonth,
                BillingYear = request.BillingYear,
                MonthlyRent = null,
                ElectricityUnitPrice = request.DefaultElectricityUnitPrice,
                WaterUnitPrice = request.DefaultWaterUnitPrice,
                ServiceCharge = request.DefaultServiceCharge,
                Notes = request.Notes
            };

            var created = await GenerateMonthlyInvoiceAsync(singleReq);
            if (created.Success && created.Data != null)
            {
                result.CreatedCount++;
                result.CreatedCodes.Add(created.Data.InvoiceCode);
            }
            else
            {
                result.SkippedCount++;
            }
        }

        if (result.CreatedCount == 0)
            return ApiResponse<BatchGenerateInvoiceResultDto>.Fail(
                $"Tất cả các phòng đã chốt điện nước kỳ {request.BillingMonth}/{request.BillingYear} đều đã có hóa đơn rồi.", 400);

        return ApiResponse<BatchGenerateInvoiceResultDto>.Ok(
            result,
            $"Đã phát hành hàng loạt {result.CreatedCount} hóa đơn (bỏ qua {result.SkippedCount} phòng đã có hóa đơn).");
    }

    public async Task<ApiResponse<InvoiceDto>> UpdateInvoiceAsync(long id, UpdateInvoiceRequest request)
    {
        var access = await GetInvoiceByIdAsync(id, null, UserRoles.Admin);
        if (!access.Success) return access;
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted);
        if (invoice == null)
            return ApiResponse<InvoiceDto>.Fail("Không tìm thấy hóa đơn.", 404);

        if (invoice.Status == InvoiceStatuses.Paid)
            return ApiResponse<InvoiceDto>.Fail("Hóa đơn đã thanh toán đủ và đã khóa, không thể chỉnh sửa.", 400);

        var newTotal = invoice.RoomCharge + invoice.ElectricityCharge + invoice.WaterCharge + request.ServiceCharge;
        if (newTotal < invoice.PaidAmount)
            return ApiResponse<InvoiceDto>.Fail($"Tổng tiền mới ({newTotal:N0}đ) không được nhỏ hơn số tiền đã thu ({invoice.PaidAmount:N0}đ).", 400);

        invoice.ServiceCharge = request.ServiceCharge;
        invoice.TotalAmount = newTotal;
        invoice.Notes = request.Notes;
        invoice.UpdatedAt = DateTime.UtcNow;

        if (invoice.PaidAmount >= invoice.TotalAmount)
        {
            invoice.Status = InvoiceStatuses.Paid;
            invoice.PaidAt = DateTime.UtcNow;
        }

        var remaining = Math.Max(0, invoice.TotalAmount - invoice.PaidAmount);
        if (remaining > 0)
        {
            invoice.VietQrPayload = _vietQrService.GenerateDynamicQr(invoice.InvoiceCode, remaining).Payload;
        }

        await _db.SaveChangesAsync();
        return ApiResponse<InvoiceDto>.Ok(MapToDto(invoice), "Cập nhật hóa đơn thành công.");
    }

    public async Task<ApiResponse<bool>> DeleteInvoiceAsync(long id)
    {
        var access = await GetInvoiceByIdAsync(id, null, UserRoles.Admin);
        if (!access.Success) return ApiResponse<bool>.Fail(access.Message, access.StatusCode);
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted);
        if (invoice == null)
            return ApiResponse<bool>.Fail("Không tìm thấy hóa đơn.", 404);

        if (invoice.Status == InvoiceStatuses.Paid || invoice.PaidAmount > 0)
            return ApiResponse<bool>.Fail("Không thể xóa hóa đơn đã phát sinh thanh toán.", 400);

        _db.Invoices.Remove(invoice);
        await _db.SaveChangesAsync();

        return ApiResponse<bool>.Ok(true, $"Đã xóa hóa đơn {invoice.InvoiceCode}.");
    }

    public async Task<ApiResponse<List<InvoiceDto>>> GetInvoicesAsync(long? currentUserId, string role, int? month = null, int? year = null, string? status = null)
    {
        var query = _db.Invoices.Where(i => !i.IsDeleted);

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null) query = query.Where(i => allowed.Contains(i.RoomId));

        if (role == UserRoles.Tenant && currentUserId.HasValue)
        {
            query = query.Where(i => i.TenantUserId == currentUserId.Value);
        }

        if (month.HasValue) query = query.Where(i => i.BillingMonth == month.Value);
        if (year.HasValue) query = query.Where(i => i.BillingYear == year.Value);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(i => i.Status == status);

        var invoices = await query
            .OrderByDescending(i => i.BillingYear)
            .ThenByDescending(i => i.BillingMonth)
            .ThenByDescending(i => i.Id)
            .ToListAsync();

        return ApiResponse<List<InvoiceDto>>.Ok(invoices.Select(MapToDto).ToList());
    }

    public async Task<ApiResponse<InvoiceDto>> GetInvoiceByIdAsync(long id, long? currentUserId, string role)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted);
        if (invoice == null)
            return ApiResponse<InvoiceDto>.Fail("Không tìm thấy hóa đơn.", 404);

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null && !allowed.Contains(invoice.RoomId))
            return ApiResponse<InvoiceDto>.Fail("Không có quyền truy cập hóa đơn hoặc chưa xác minh được quyền.", 403);

        if (role == UserRoles.Tenant && currentUserId.HasValue && invoice.TenantUserId != currentUserId.Value)
            return ApiResponse<InvoiceDto>.Fail("Bạn không có quyền xem hóa đơn này.", 403);

        return ApiResponse<InvoiceDto>.Ok(MapToDto(invoice));
    }

    public async Task<ApiResponse<bool>> HasUnpaidInvoicesAsync(long roomId)
    {
        var hasUnpaid = await _db.Invoices.AnyAsync(i =>
            !i.IsDeleted &&
            i.RoomId == roomId &&
            i.Status != InvoiceStatuses.Paid);

        return ApiResponse<bool>.Ok(hasUnpaid);
    }

    private InvoiceDto MapToDto(Invoice i)
    {
        var remaining = Math.Max(0, i.TotalAmount - i.PaidAmount);
        var qr = remaining > 0 ? _vietQrService.GenerateDynamicQr(i.InvoiceCode, remaining) : null;

        return new InvoiceDto
        {
            Id = i.Id,
            InvoiceCode = i.InvoiceCode,
            ContractId = i.ContractId,
            RoomId = i.RoomId,
            RoomCode = i.RoomCode,
            TenantName = i.TenantName,
            TenantUserId = i.TenantUserId,
            BillingMonth = i.BillingMonth,
            BillingYear = i.BillingYear,
            RoomCharge = i.RoomCharge,
            ElectricityCharge = i.ElectricityCharge,
            WaterCharge = i.WaterCharge,
            ServiceCharge = i.ServiceCharge,
            TotalAmount = i.TotalAmount,
            PaidAmount = i.PaidAmount,
            DueDate = i.DueDate,
            PaidAt = i.PaidAt,
            Status = i.Status,
            VietQrPayload = qr?.Payload ?? i.VietQrPayload,
            VietQrImageUrl = qr?.QrImageUrl,
            Notes = i.Notes,
            CreatedAt = i.CreatedAt
        };
    }
}
