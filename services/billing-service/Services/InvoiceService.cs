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
    Task<ApiResponse<InvoiceDto>> GenerateMonthlyInvoiceAsync(GenerateInvoiceRequest request, long? actorUserId = null, string? actorRole = null);
    Task<ApiResponse<BatchGenerateInvoiceResultDto>> GenerateBatchInvoicesAsync(BatchGenerateInvoiceRequest request, long? actorUserId = null, string? actorRole = null);
    Task<ApiResponse<BatchInvoicePreviewDto>> GetBatchPreviewAsync(int month, int year, long? actorUserId = null, string? actorRole = null, long? branchId = null);
    Task<ApiResponse<InvoiceDto>> UpdateInvoiceAsync(long id, UpdateInvoiceRequest request, long? currentUserId = null, string? role = null);
    Task<ApiResponse<bool>> DeleteInvoiceAsync(long id, long? currentUserId = null, string? role = null);
    Task<ApiResponse<List<InvoiceDto>>> GetInvoicesAsync(long? currentUserId, string role, int? month = null, int? year = null, string? status = null, long? roomId = null);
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

    public async Task<ApiResponse<InvoiceDto>> GenerateMonthlyInvoiceAsync(GenerateInvoiceRequest request, long? actorUserId = null, string? actorRole = null)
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
        if (!snapshot.ContractServiceReachable)
            return ApiResponse<InvoiceDto>.Fail("Chưa thể xác minh hợp đồng với dịch vụ Contract. Vui lòng thử lại, hóa đơn chưa được tạo.", 503);
        if (!snapshot.HasActiveContract)
            return ApiResponse<InvoiceDto>.Fail($"Phòng {meter.RoomCode} hiện không có hợp đồng đang hiệu lực (ACTIVE), không thể lập hóa đơn.", 400);

        var ownerLandlordId = snapshot.LandlordId > 0 ? snapshot.LandlordId : (actorRole == UserRoles.Landlord ? actorUserId ?? 0 : 0);
        if (actorRole == UserRoles.Landlord && actorUserId.HasValue && ownerLandlordId > 0 && ownerLandlordId != actorUserId.Value)
            return ApiResponse<InvoiceDto>.Fail("Bạn không có quyền lập hóa đơn cho phòng của chủ trọ khác.", 403);

        // Sprint 2 (4.1): Kéo các phiếu sửa chữa RESOLVED có tenantCharge > 0 chưa quyết toán từ Commerce Service
        var (commerceReachable, unbilledCharges) = await _externalClient.GetUnbilledMaintenanceChargesAsync(snapshot.ContractId);
        var maintenanceCharge = commerceReachable ? unbilledCharges.Sum(x => x.TenantCharge) : 0m;

        var elecUsed = meter.ElectricityNew - meter.ElectricityOld;
        var waterUsed = meter.WaterNew - meter.WaterOld;

        var roomCharge = snapshot.MonthlyRent;
        var electricityCharge = elecUsed * snapshot.ElectricityUnitPrice;
        var waterCharge = waterUsed * snapshot.WaterUnitPrice;
        var serviceCharge = request.ServiceCharge;
        var totalAmount = roomCharge + electricityCharge + waterCharge + serviceCharge + maintenanceCharge;

        // Fix Sprint 1: Sinh mã theo Max suffix + 1 để không bị trùng khi xóa hóa đơn
        var prefix = $"INV-{request.BillingYear}{request.BillingMonth:D2}-";
        var existingCodes = await _db.Invoices
            .Where(i => i.BillingYear == request.BillingYear && i.BillingMonth == request.BillingMonth && i.InvoiceCode.StartsWith(prefix))
            .Select(i => i.InvoiceCode)
            .ToListAsync();
        var maxSeq = existingCodes
            .Select(c => int.TryParse(c[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
        var invoiceCode = $"{prefix}{(maxSeq + 1):D3}";

        var bankAccount = await GetBankAccountAsync(ownerLandlordId);
        var qrResult = _vietQrService.GenerateDynamicQr(invoiceCode, totalAmount, bankAccount);

        var noteParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.Notes)) noteParts.Add(request.Notes.Trim());
        if (unbilledCharges.Count > 0)
            noteParts.Add($"Gồm {unbilledCharges.Count} phiếu sửa chữa (#{string.Join(", #", unbilledCharges.Select(t => t.TicketId))}): {maintenanceCharge:N0}đ");

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var invoice = new Invoice
            {
                InvoiceCode = invoiceCode,
                LandlordId = ownerLandlordId,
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
                MaintenanceCharge = maintenanceCharge,
                TotalAmount = totalAmount,
                PaidAmount = 0m,
                DueDate = DateTime.UtcNow.AddDays(5),
                Status = InvoiceStatuses.Issued,
                VietQrPayload = qrResult.Payload,
                Notes = noteParts.Count > 0 ? string.Join(" | ", noteParts) : null,
                CreatedAt = DateTime.UtcNow
            };

            _db.Invoices.Add(invoice);
            await _db.SaveChangesAsync();

            // Đánh dấu đã quyết toán từng phiếu sửa chữa bên Commerce để kỳ sau không cộng trùng
            foreach (var ticket in unbilledCharges)
            {
                var marked = await _externalClient.MarkMaintenanceTicketBilledAsync(ticket.TicketId, invoice.Id);
                if (!marked)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<InvoiceDto>.Fail(
                        $"Không thể chốt phí sửa chữa phiếu #{ticket.TicketId} với Commerce Service. Hóa đơn chưa được tạo để tránh tính trùng.", 503);
                }
            }

            await transaction.CommitAsync();

            var msg = unbilledCharges.Count > 0
                ? $"Phát hành hóa đơn {invoiceCode} thành công (đã cộng {maintenanceCharge:N0}đ phí sửa chữa từ {unbilledCharges.Count} phiếu)."
                : $"Phát hành hóa đơn {invoiceCode} và tạo mã VietQR thành công.";
            return ApiResponse<InvoiceDto>.Ok(MapToDto(invoice, bankAccount), msg);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return ApiResponse<InvoiceDto>.Fail($"Lỗi khi phát hành hóa đơn: {ex.Message}", 500);
        }
    }

    public async Task<ApiResponse<BatchInvoicePreviewDto>> GetBatchPreviewAsync(int month, int year, long? actorUserId = null, string? actorRole = null, long? branchId = null)
    {
        if (month is < 1 or > 12 || year is < 2020 or > 2100)
            return ApiResponse<BatchInvoicePreviewDto>.Fail("Kỳ tính tiền (tháng/năm) không hợp lệ.", 400);

        var (elecPrice, waterPrice, defaultSvc, isFallback) = await GetLandlordPricingAsync(actorUserId, actorRole);

        var (contractReachable, activeRooms) = await _externalClient.GetActiveRoomContractsAsync();
        if (!contractReachable)
            return ApiResponse<BatchInvoicePreviewDto>.Fail("Chưa thể kết nối Contract Service để lấy danh sách phòng đang thuê.", 503);

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null)
            activeRooms = activeRooms.Where(r => allowed.Contains(r.RoomId)).ToList();

        if (branchId.HasValue && branchId.Value > 0)
            activeRooms = activeRooms.Where(r => r.BranchId == branchId.Value).ToList();

        var activeRoomIds = activeRooms.Select(r => r.RoomId).ToList();

        var metersByRoom = activeRoomIds.Count > 0
            ? (await _db.MeterReadings.AsNoTracking()
                .Where(m => !m.IsDeleted && activeRoomIds.Contains(m.RoomId) && m.BillingMonth == month && m.BillingYear == year)
                .ToListAsync())
                .GroupBy(m => m.RoomId)
                .ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<long, MeterReading>();

        var invoicedRoomIds = activeRoomIds.Count > 0
            ? (await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && activeRoomIds.Contains(i.RoomId) && i.BillingMonth == month && i.BillingYear == year)
                .Select(i => i.RoomId)
                .ToListAsync()).ToHashSet()
            : new HashSet<long>();

        // Gợi ý Phí dịch vụ theo hóa đơn gần nhất của chính phòng đó (không cần sửa Contract Service)
        var lastServiceByRoom = new Dictionary<long, decimal>();
        if (activeRoomIds.Count > 0)
        {
            var prevInvoices = await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && activeRoomIds.Contains(i.RoomId))
                .OrderByDescending(i => i.BillingYear)
                .ThenByDescending(i => i.BillingMonth)
                .ThenByDescending(i => i.Id)
                .Select(i => new { i.RoomId, i.ServiceCharge })
                .ToListAsync();

            foreach (var pi in prevInvoices)
            {
                if (!lastServiceByRoom.ContainsKey(pi.RoomId))
                    lastServiceByRoom[pi.RoomId] = pi.ServiceCharge;
            }
        }

        var preview = new BatchInvoicePreviewDto
        {
            BillingMonth = month,
            BillingYear = year,
            ElectricityUnitPrice = elecPrice,
            WaterUnitPrice = waterPrice,
            DefaultServiceCharge = defaultSvc,
            IsDefaultPricingFallback = isFallback,
            CommerceReachable = true
        };

        var readyCandidates = new List<(ActiveRoomContractOption Room, MeterReading Meter)>();
        foreach (var room in activeRooms)
        {
            if (invoicedRoomIds.Contains(room.RoomId))
            {
                preview.InvoicedCount++;
                continue;
            }

            if (!metersByRoom.TryGetValue(room.RoomId, out var meter))
            {
                preview.MissingMeterRooms.Add(new MissingMeterRoomDto
                {
                    BranchId = room.BranchId,
                    BranchName = room.BranchName,
                    RoomId = room.RoomId,
                    RoomCode = room.RoomCode,
                    TenantName = room.TenantName
                });
                continue;
            }

            readyCandidates.Add((room, meter));
        }

        // Kéo trước phí sửa chữa chưa quyết toán từ Commerce Service song song cho các phòng sẵn sàng
        var maintTasks = readyCandidates.Select(async item =>
        {
            var (reachable, charges) = await _externalClient.GetUnbilledMaintenanceChargesAsync(item.Room.ContractId);
            return (item.Room.RoomId, Reachable: reachable, Total: reachable ? charges.Sum(c => c.TenantCharge) : 0m, Count: reachable ? charges.Count : 0);
        }).ToList();

        var maintResults = await Task.WhenAll(maintTasks);
        var maintMap = maintResults.ToDictionary(x => x.RoomId);
        if (maintResults.Any(x => !x.Reachable))
            preview.CommerceReachable = false;

        foreach (var (room, meter) in readyCandidates)
        {
            var elecUsed = meter.ElectricityNew - meter.ElectricityOld;
            var waterUsed = meter.WaterNew - meter.WaterOld;
            var hasPrevSvc = lastServiceByRoom.TryGetValue(room.RoomId, out var prevSvc);
            maintMap.TryGetValue(room.RoomId, out var maint);

            preview.ReadyRooms.Add(new BatchInvoicePreviewRoomDto
            {
                BranchId = room.BranchId,
                BranchName = room.BranchName,
                RoomId = room.RoomId,
                ContractId = room.ContractId,
                RoomCode = room.RoomCode,
                TenantName = room.TenantName,
                MonthlyRent = room.MonthlyRent > 0 ? room.MonthlyRent : 2500000m,
                ElectricityOld = meter.ElectricityOld,
                ElectricityNew = meter.ElectricityNew,
                WaterOld = meter.WaterOld,
                WaterNew = meter.WaterNew,
                SuggestedServiceCharge = hasPrevSvc ? prevSvc : defaultSvc,
                HasPreviousServiceCharge = hasPrevSvc,
                MaintenanceCharge = maint.Total,
                MaintenanceTicketCount = maint.Count,
                HasAnomalyWarning = elecUsed > 500 || waterUsed > 50
            });
        }

        preview.ReadyCount = preview.ReadyRooms.Count;
        preview.MissingMeterCount = preview.MissingMeterRooms.Count;

        return ApiResponse<BatchInvoicePreviewDto>.Ok(preview);
    }

    public async Task<ApiResponse<BatchGenerateInvoiceResultDto>> GenerateBatchInvoicesAsync(BatchGenerateInvoiceRequest request, long? actorUserId = null, string? actorRole = null)
    {
        if (request.SavePricingAsDefault &&
            string.Equals(actorRole, UserRoles.Landlord, StringComparison.OrdinalIgnoreCase) &&
            actorUserId.HasValue && actorUserId.Value > 0)
        {
            await UpsertLandlordPricingAsync(
                actorUserId.Value,
                request.DefaultElectricityUnitPrice,
                request.DefaultWaterUnitPrice,
                request.DefaultServiceCharge);
        }

        var meters = await _db.MeterReadings
            .Where(m => !m.IsDeleted && m.BillingMonth == request.BillingMonth && m.BillingYear == request.BillingYear)
            .OrderBy(m => m.RoomCode)
            .ToListAsync();

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null) meters = meters.Where(m => allowed.Contains(m.RoomId)).ToList();

        Dictionary<long, BatchInvoiceItemRequest>? selectedItems = null;
        if (request.Items is { Count: > 0 })
        {
            selectedItems = request.Items
                .GroupBy(x => x.RoomId)
                .ToDictionary(g => g.Key, g => g.Last());
            meters = meters.Where(m => selectedItems.ContainsKey(m.RoomId)).ToList();
        }

        if (!meters.Any())
            return ApiResponse<BatchGenerateInvoiceResultDto>.Fail(
                selectedItems != null
                    ? $"Các phòng đã chọn chưa chốt chỉ số điện nước kỳ {request.BillingMonth}/{request.BillingYear}."
                    : $"Chưa có phòng nào chốt chỉ số điện nước kỳ {request.BillingMonth}/{request.BillingYear}.", 400);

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

            BatchInvoiceItemRequest? customItem = null;
            selectedItems?.TryGetValue(meter.RoomId, out customItem);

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
                ServiceCharge = customItem != null ? customItem.ServiceCharge : request.DefaultServiceCharge,
                Notes = !string.IsNullOrWhiteSpace(customItem?.Notes) ? customItem!.Notes : request.Notes
            };

            var created = await GenerateMonthlyInvoiceAsync(singleReq, actorUserId, actorRole);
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
                $"Không tạo thêm được hóa đơn nào cho kỳ {request.BillingMonth}/{request.BillingYear} (các phòng đã có hóa đơn hoặc chưa có hợp đồng ACTIVE).", 400);

        return ApiResponse<BatchGenerateInvoiceResultDto>.Ok(
            result,
            $"Đã phát hành {result.CreatedCount} hóa đơn kỳ {request.BillingMonth}/{request.BillingYear}" +
            (result.SkippedCount > 0 ? $" (bỏ qua {result.SkippedCount} phòng đã lập hoặc chưa đủ điều kiện)." : "."));
    }

    private async Task<(decimal ElectricityPrice, decimal WaterPrice, decimal DefaultServiceCharge, bool IsFallback)> GetLandlordPricingAsync(long? actorUserId, string? actorRole)
    {
        if (string.Equals(actorRole, UserRoles.Landlord, StringComparison.OrdinalIgnoreCase) &&
            actorUserId.HasValue && actorUserId.Value > 0)
        {
            var entity = await _db.LandlordBillingSettings.AsNoTracking()
                .FirstOrDefaultAsync(s => !s.IsDeleted && s.LandlordId == actorUserId.Value);
            if (entity != null)
                return (entity.ElectricityUnitPrice, entity.WaterUnitPrice, entity.DefaultServiceCharge, false);
        }

        return (3500m, 15000m, 100000m, true);
    }

    private async Task UpsertLandlordPricingAsync(long landlordId, decimal electricityPrice, decimal waterPrice, decimal defaultServiceCharge)
    {
        var entity = await _db.LandlordBillingSettings
            .FirstOrDefaultAsync(s => !s.IsDeleted && s.LandlordId == landlordId);

        if (entity == null)
        {
            _db.LandlordBillingSettings.Add(new LandlordBillingSettings
            {
                LandlordId = landlordId,
                ElectricityUnitPrice = electricityPrice,
                WaterUnitPrice = waterPrice,
                DefaultServiceCharge = defaultServiceCharge,
                CreatedAt = DateTime.UtcNow
            });
        }
        else
        {
            entity.ElectricityUnitPrice = electricityPrice;
            entity.WaterUnitPrice = waterPrice;
            entity.DefaultServiceCharge = defaultServiceCharge;
            entity.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
    }

    public async Task<ApiResponse<InvoiceDto>> UpdateInvoiceAsync(long id, UpdateInvoiceRequest request, long? currentUserId = null, string? role = null)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted);
        if (invoice == null)
            return ApiResponse<InvoiceDto>.Fail("Không tìm thấy hóa đơn.", 404);

        if (!await CanManageInvoiceAsync(invoice, currentUserId, role))
            return ApiResponse<InvoiceDto>.Fail("Bạn không có quyền chỉnh sửa hóa đơn của chủ trọ khác.", 403);

        if (invoice.Status == InvoiceStatuses.Paid)
            return ApiResponse<InvoiceDto>.Fail("Hóa đơn đã thanh toán đủ và đã khóa, không thể chỉnh sửa.", 400);

        var newTotal = invoice.RoomCharge + invoice.ElectricityCharge + invoice.WaterCharge + request.ServiceCharge + invoice.MaintenanceCharge;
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

        var bankAccount = await GetBankAccountAsync(invoice.LandlordId);
        var remaining = Math.Max(0, invoice.TotalAmount - invoice.PaidAmount);
        if (remaining > 0)
        {
            invoice.VietQrPayload = _vietQrService.GenerateDynamicQr(invoice.InvoiceCode, remaining, bankAccount).Payload;
        }

        await _db.SaveChangesAsync();
        return ApiResponse<InvoiceDto>.Ok(MapToDto(invoice, bankAccount), "Cập nhật hóa đơn thành công.");
    }

    public async Task<ApiResponse<bool>> DeleteInvoiceAsync(long id, long? currentUserId = null, string? role = null)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted);
        if (invoice == null)
            return ApiResponse<bool>.Fail("Không tìm thấy hóa đơn.", 404);

        if (!await CanManageInvoiceAsync(invoice, currentUserId, role))
            return ApiResponse<bool>.Fail("Bạn không có quyền xóa hóa đơn của chủ trọ khác.", 403);

        if (invoice.Status == InvoiceStatuses.Paid || invoice.PaidAmount > 0)
            return ApiResponse<bool>.Fail("Không thể xóa hóa đơn đã phát sinh thanh toán.", 400);

        _db.Invoices.Remove(invoice);
        await _db.SaveChangesAsync();

        return ApiResponse<bool>.Ok(true, $"Đã xóa hóa đơn {invoice.InvoiceCode}.");
    }

    public async Task<ApiResponse<List<InvoiceDto>>> GetInvoicesAsync(long? currentUserId, string role, int? month = null, int? year = null, string? status = null, long? roomId = null)
    {
        var query = _db.Invoices.Where(i => !i.IsDeleted);

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null) query = query.Where(i => allowed.Contains(i.RoomId));

        if (role == UserRoles.Landlord && currentUserId.HasValue)
        {
            query = query.Where(i => i.LandlordId == 0 || i.LandlordId == currentUserId.Value);
        }
        else if (role == UserRoles.Tenant && currentUserId.HasValue)
        {
            query = query.Where(i => i.TenantUserId == currentUserId.Value);
        }

        if (month.HasValue) query = query.Where(i => i.BillingMonth == month.Value);
        if (year.HasValue) query = query.Where(i => i.BillingYear == year.Value);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(i => i.Status == status);
        if (roomId.HasValue && roomId.Value > 0) query = query.Where(i => i.RoomId == roomId.Value);

        var invoices = await query
            .OrderByDescending(i => i.BillingYear)
            .ThenByDescending(i => i.BillingMonth)
            .ThenByDescending(i => i.Id)
            .ToListAsync();

        var landlordIds = invoices.Select(i => i.LandlordId).Where(id => id > 0).Distinct().ToList();
        var bankMap = landlordIds.Count > 0
            ? await _db.LandlordBankAccounts.AsNoTracking()
                .Where(b => !b.IsDeleted && landlordIds.Contains(b.LandlordId))
                .ToDictionaryAsync(b => b.LandlordId)
            : new Dictionary<long, LandlordBankAccount>();

        var dtos = invoices.Select(i =>
        {
            bankMap.TryGetValue(i.LandlordId, out var bank);
            return MapToDto(i, bank);
        }).ToList();

        return ApiResponse<List<InvoiceDto>>.Ok(dtos);
    }

    public async Task<ApiResponse<InvoiceDto>> GetInvoiceByIdAsync(long id, long? currentUserId, string role)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted);
        if (invoice == null)
            return ApiResponse<InvoiceDto>.Fail("Không tìm thấy hóa đơn.", 404);

        if (role == UserRoles.Tenant)
        {
            if (!currentUserId.HasValue || invoice.TenantUserId != currentUserId.Value)
                return ApiResponse<InvoiceDto>.Fail("Bạn không có quyền xem hóa đơn này.", 403);
        }
        else if (!await CanManageInvoiceAsync(invoice, currentUserId, role))
        {
            return ApiResponse<InvoiceDto>.Fail("Không có quyền truy cập hóa đơn hoặc chưa xác minh được quyền.", 403);
        }

        var bank = await GetBankAccountAsync(invoice.LandlordId);
        return ApiResponse<InvoiceDto>.Ok(MapToDto(invoice, bank));
    }

    public async Task<ApiResponse<bool>> HasUnpaidInvoicesAsync(long roomId)
    {
        var hasUnpaid = await _db.Invoices.AnyAsync(i =>
            !i.IsDeleted &&
            i.RoomId == roomId &&
            i.Status != InvoiceStatuses.Paid);

        return ApiResponse<bool>.Ok(hasUnpaid);
    }

    private async Task<bool> CanManageInvoiceAsync(Invoice invoice, long? currentUserId, string? role)
    {
        if (string.Equals(role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(role, UserRoles.Landlord, StringComparison.OrdinalIgnoreCase))
        {
            if (currentUserId.HasValue && invoice.LandlordId > 0 && invoice.LandlordId != currentUserId.Value)
                return false;
        }

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null && !allowed.Contains(invoice.RoomId))
            return false;

        return true;
    }

    private Task<LandlordBankAccount?> GetBankAccountAsync(long landlordId)
    {
        if (landlordId <= 0) return Task.FromResult<LandlordBankAccount?>(null);
        return _db.LandlordBankAccounts.AsNoTracking()
            .FirstOrDefaultAsync(b => !b.IsDeleted && b.LandlordId == landlordId);
    }

    private InvoiceDto MapToDto(Invoice i, LandlordBankAccount? bankAccount)
    {
        var remaining = Math.Max(0, i.TotalAmount - i.PaidAmount);
        var qr = remaining > 0 ? _vietQrService.GenerateDynamicQr(i.InvoiceCode, remaining, bankAccount) : null;

        return new InvoiceDto
        {
            Id = i.Id,
            InvoiceCode = i.InvoiceCode,
            LandlordId = i.LandlordId,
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
            MaintenanceCharge = i.MaintenanceCharge,
            TotalAmount = i.TotalAmount,
            PaidAmount = i.PaidAmount,
            DueDate = i.DueDate,
            PaidAt = i.PaidAt,
            Status = i.Status,
            VietQrPayload = qr?.Payload ?? i.VietQrPayload,
            VietQrImageUrl = qr?.QrImageUrl,
            BankId = qr?.BankId ?? bankAccount?.BankId,
            BankAccountNo = qr?.AccountNo ?? bankAccount?.AccountNo,
            BankAccountName = qr?.AccountName ?? bankAccount?.AccountName,
            Notes = i.Notes,
            CreatedAt = i.CreatedAt
        };
    }
}