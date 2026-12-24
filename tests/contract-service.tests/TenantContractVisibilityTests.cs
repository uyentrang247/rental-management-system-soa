using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

public class TenantContractVisibilityTests(ContractApiFixture api) : IClassFixture<ContractApiFixture>
{
    [Fact]
    public async Task TenantCannotListOrOpenDraftEvenWhenLinkedToTheirAccount()
    {
        await using (var db = new ContractDbContext(new DbContextOptionsBuilder<ContractDbContext>()
            .UseSqlite($"Data Source={Path.Combine(api.Directory, "service.db")};Pooling=False").Options))
        {
            var contract = (await db.TenancyContracts.FindAsync(1L))!;
            contract.Status = "DRAFT";
            await db.SaveChangesAsync();
        }

        var tenant = api.Token("TENANT", "101");
        using var list = await api.SendAsync(HttpMethod.Get, "/api/contracts", tenant);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.DoesNotContain(json.RootElement.GetProperty("data").EnumerateArray(),
            item => item.GetProperty("id").GetInt64() == 1);

        using var details = await api.SendAsync(HttpMethod.Get, "/api/contracts/1", tenant);
        Assert.Equal(HttpStatusCode.Forbidden, details.StatusCode);
    }
}
