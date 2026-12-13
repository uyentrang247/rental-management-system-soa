using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RentalManagement.Common;

namespace RentalManagement.Services.Commerce.Services;

public class BillingIncomeClient(HttpClient client)
{
    public async Task<ApiResponse<List<PaidInvoiceIncome>>> GetAsync(CancellationToken cancellationToken, int? year = null)
    {
        try
        {
            using var response = await client.GetAsync($"/api/billing/income?year={year ?? DateTime.UtcNow.AddHours(7).Year}", cancellationToken);
            if (!response.IsSuccessStatusCode) return Unavailable();
            var result = await response.Content.ReadFromJsonAsync<ApiResponse<List<PaidInvoiceIncome>>>(cancellationToken);
            if (result is not { Success: true, Data: not null }) return Unavailable();
            if (result.Data.Any(i => i.Id <= 0 || i.Status == "PAID" &&
                    (i.PaidAt is null || i.RoomCharge < 0 || i.ElectricityCharge < 0 || i.WaterCharge < 0 ||
                     i.TotalAmount < i.RoomCharge + i.ElectricityCharge + i.WaterCharge)) ||
                result.Data.Select(i => i.Id).Distinct().Count() != result.Data.Count) return Unavailable();
            return ApiResponse<List<PaidInvoiceIncome>>.Ok(result.Data.Where(i => i.Status == "PAID" && i.PaidAmount >= i.TotalAmount).ToList());
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or NotSupportedException ||
            exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        { return Unavailable(); }
    }

    private static ApiResponse<List<PaidInvoiceIncome>> Unavailable() =>
        ApiResponse<List<PaidInvoiceIncome>>.Fail("Chưa xác minh được doanh thu thực thu từ Billing. Vui lòng thử lại, chưa thể tính lãi/lỗ.", 503);
}

public class PaidInvoiceIncome
{
    [JsonRequired] public long Id { get; set; }
    [JsonRequired] public string Status { get; set; } = "";
    [JsonRequired] public DateTime? PaidAt { get; set; }
    [JsonRequired] public decimal RoomCharge { get; set; }
    [JsonRequired] public decimal ElectricityCharge { get; set; }
    [JsonRequired] public decimal WaterCharge { get; set; }
    [JsonRequired] public decimal TotalAmount { get; set; }
    [JsonRequired] public decimal PaidAmount { get; set; }
    public decimal Revenue => RoomCharge + ElectricityCharge + WaterCharge;
}
