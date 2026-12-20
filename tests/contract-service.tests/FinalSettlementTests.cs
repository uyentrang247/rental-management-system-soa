using System.Net;
using System.Net.Http.Json;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

public class FinalSettlementTests
{
    [Theory]
    [InlineData(true, 11, 12, 10, true)]
    [InlineData(false, 11, 12, 10, true)]
    [InlineData(true, 99, 12, 10, false)]
    [InlineData(true, 11, 11, 10, false)]
    [InlineData(true, 11, 12, 9, false)]
    public async Task RequiresFinalPeriodInvoiceForContractAndMatchingFinalMeter(bool paid, long contractId, int month, int reading, bool expected)
    {
        using var client = new HttpClient(new Handler(paid, contractId, month, reading)) { BaseAddress = new Uri("http://billing.test") };
        var service = new ExternalServiceClient(new Factory(client));
        Assert.Equal(expected, await service.IsFinalPeriodBilledAsync(11, 1, new TerminateContractDto
        {
            ActualEndDate = new DateTime(2026, 12, 8), FinalElectricReading = 10, FinalWaterReading = 2
        }));
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
    private sealed class Handler(bool paid, long contractId, int month, int reading) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            object body = request.RequestUri!.AbsolutePath.StartsWith("/api/invoices")
                ? new { success = true, data = new[] { new { contractId, roomId = 1, billingMonth = month, billingYear = 2026,
                    status = paid ? "PAID" : "ISSUED", paidAmount = paid ? 100 : 0, totalAmount = 100 } } }
                : new { success = true, data = new[] { new { roomId = 1, billingMonth = 12, billingYear = 2026, electricityNew = reading, waterNew = 2 } } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }
}
