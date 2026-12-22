using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Monitoring;

public class TracedExternalClient(ExternalServiceClient inner, SoaJournal journal) : IExternalServiceClient
{
    public Task<long?> FindTenantAccountAsync(string phoneNumber) =>
        journal.StepAsync("Auth", "Đối soát tài khoản đã cấp", () => inner.FindTenantAccountAsync(phoneNumber), r => r is > 0);
    public Task<(bool IsAvailable, int MaxOccupants, string RoomCode)> CheckRoomAvailabilityAsync(long roomId) =>
        journal.StepAsync("Room", "Kiểm tra phòng", () => inner.CheckRoomAvailabilityAsync(roomId), r => r.IsAvailable);
    public Task<bool> UpdateRoomStatusAsync(long roomId, string status, long contractId) =>
        journal.StepAsync("Room", $"Đổi trạng thái phòng → {status}", () => inner.UpdateRoomStatusAsync(roomId, status, contractId), r => r);
    public Task<ProvisionTenantResponse?> ProvisionTenantAccountAsync(ProvisionTenantRequest request) =>
        journal.StepAsync("Auth", "Cấp hoặc kích hoạt tài khoản", () => inner.ProvisionTenantAccountAsync(request), r => r is not null);
    public Task<bool> DeactivateTenantAccountAsync(long userId) =>
        journal.StepAsync("Auth", "Khóa tài khoản", () => inner.DeactivateTenantAccountAsync(userId), r => r);
    public Task<bool> ReactivateTenantAccountAsync(long userId) =>
        journal.StepAsync("Auth", "Mở lại tài khoản", () => inner.ReactivateTenantAccountAsync(userId), r => r);
    public Task<bool> HasUnpaidInvoicesAsync(long roomId) =>
        journal.StepAsync("Billing", "Kiểm tra không còn công nợ", () => inner.HasUnpaidInvoicesAsync(roomId), r => !r);
    public Task<bool> IsFinalPeriodBilledAsync(long contractId, long roomId, TerminateContractDto request) =>
        journal.StepAsync("Billing", "Đối chiếu hóa đơn kỳ cuối và chỉ số cuối", () => inner.IsFinalPeriodBilledAsync(contractId, roomId, request), r => r);
    public Task<BillingDebtSnapshot?> GetOutstandingDebtAsync(long contractId) =>
        journal.StepAsync("Billing", "Lấy công nợ chưa thanh toán để cấn trừ cọc", () => inner.GetOutstandingDebtAsync(contractId), r => r is not null);
}
