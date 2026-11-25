using System.Net.Http.Json;
using System.Text.Json;
using RentalManagement.Common;

namespace RentalManagement.Services.Commerce.Services;

public record TenantContract(long Id, long LandlordId, long RoomId, DateTime StartDate, DateTime EndDate, string Status);

public class ContractLookupClient(HttpClient client)
{
    public async Task<ApiResponse<List<TenantContract>>> GetActiveAsync(long userId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetFromJsonAsync<ApiResponse<List<TenantContract>>>(
                $"/api/contracts?tenantUserId={userId}&status=ACTIVE", cancellationToken);
            if (response is { Success: true, Data: not null })
            {
                var today = DateTime.UtcNow.AddHours(7).Date;
                return ApiResponse<List<TenantContract>>.Ok(response.Data.Where(contract =>
                    contract.Status == "ACTIVE" && contract.StartDate.Date <= today && contract.EndDate.Date >= today)
                    .ToList());
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException ||
                                           exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return ApiResponse<List<TenantContract>>.Fail("Chưa thể xác minh hợp đồng. Vui lòng thử lại.", 503);
        }

        return ApiResponse<List<TenantContract>>.Fail("Chưa thể xác minh hợp đồng. Vui lòng thử lại.", 503);
    }
}
