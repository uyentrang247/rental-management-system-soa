using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

public class ContractAuthorizationTests(ContractApiFixture api) : IClassFixture<ContractApiFixture>
{
    [Theory]
    [InlineData("LANDLORD", 403)]
    [InlineData("TENANT", 403)]
    [InlineData("ADMIN", 409)]
    public async Task RecoveryRequiresAdminAndPendingContract(string role, int status)
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/recover?target=DRAFT", api.Token(role), new { });
        Assert.Equal(status, (int)response.StatusCode);
    }
    [Fact]
    public async Task Pagination_IsStableAndPreservesOwnerScope()
    {
        var ids = new List<long>();
        foreach (var page in new[] { 1, 2 })
        {
            using var response = await api.SendAsync(HttpMethod.Get,
                $"/api/contracts?page={page}&pageSize=1", api.Token("LANDLORD", "1"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(page == 1 ? "true" : "false", response.Headers.GetValues("X-Has-Next").Single());
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var items = json.RootElement.GetProperty("data").EnumerateArray().ToArray();
            Assert.Single(items);
            Assert.Equal(1, items[0].GetProperty("landlordId").GetInt64());
            ids.Add(items[0].GetProperty("id").GetInt64());
        }
        Assert.Equal(2, ids.Distinct().Count());
    }

    [Theory]
    [InlineData("page=0&pageSize=20")]
    [InlineData("page=1&pageSize=101")]
    public async Task Pagination_RejectsInvalidBounds(string query)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts?" + query, api.Token());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
    [Theory]
    [InlineData("/api/contracts")]
    [InlineData("/api/contracts/1")]
    [InlineData("/api/contracts/1/members")]
    [InlineData("/api/tenants")]
    public async Task AnonymousReads_Return401(string path)
    {
        using var response = await api.Client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("signature")]
    [InlineData("audience")]
    [InlineData("issuer")]
    [InlineData("missing-id")]
    [InlineData("zero-id")]
    public async Task InvalidToken_Returns401(string kind)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts", api.Token(kind: kind));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("LANDLORD", "1", "?landlordId=2", 1, 3)]
    [InlineData("TENANT", "101", "?tenantUserId=202", 1, 1)]
    [InlineData("ADMIN", "9", "", 1, 3)]
    public async Task List_IsScopedToSignedIdentity(string role, string id, string query, int firstId, int lastId)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts" + query, api.Token(role, id));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var ids = json.RootElement.GetProperty("data").EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).Order().ToArray();
        Assert.Equal(role == "ADMIN" ? [1, 2, 3, 4] : firstId == lastId ? [firstId] : new[] { firstId, lastId }, ids);
    }

    [Theory]
    [InlineData("LANDLORD", "2")]
    [InlineData("TENANT", "202")]
    public async Task OtherUsersCannotReadContractOrMembers(string role, string id)
    {
        foreach (var path in new[] { "/api/contracts/1", "/api/contracts/1/members" })
        {
            using var response = await api.SendAsync(HttpMethod.Get, path, api.Token(role, id));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("LANDLORD", "1")]
    [InlineData("TENANT", "101")]
    [InlineData("ADMIN", "9")]
    public async Task OwnerAndTenantCanReadTheirContractAndMembers(string role, string id)
    {
        foreach (var path in new[] { "/api/contracts/1", "/api/contracts/1/members" })
        {
            using var response = await api.SendAsync(HttpMethod.Get, path, api.Token(role, id));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task UnknownRole_Returns403()
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts", api.Token("OTHER"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task TenantCannotBrowseTenantDirectory()
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/tenants", api.Token("TENANT", "101"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task LandlordDirectory_IgnoresForgedOwnerFilter()
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/tenants?landlordId=2", api.Token("LANDLORD", "1"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var tenants = json.RootElement.GetProperty("data").EnumerateArray().ToArray();
        Assert.NotEmpty(tenants);
        Assert.All(tenants, item => Assert.Equal(1, item.GetProperty("landlordId").GetInt64()));
    }

    [Fact]
    public async Task LandlordCannotUpdateAnotherOwnersTenant()
    {
        using var response = await api.SendAsync(HttpMethod.Put, "/api/tenants/2", api.Token("LANDLORD", "1"),
            new { landlordId = 1, fullName = "Forbidden edit", identityCard = "000000000002", phoneNumber = "0900000002" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task NewTenantOwner_ComesFromToken()
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/tenants", api.Token("LANDLORD", "1"),
            new { landlordId = 2, fullName = "Test tenant", identityCard = "999999999999", phoneNumber = "0909999999" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, json.RootElement.GetProperty("data").GetProperty("landlordId").GetInt64());
    }

    [Theory]
    [InlineData("POST", "/api/contracts/1/activate")]
    [InlineData("POST", "/api/contracts/1/terminate")]
    [InlineData("POST", "/api/contracts/1/renew")]
    [InlineData("POST", "/api/contracts/1/members")]
    [InlineData("DELETE", "/api/contracts/1/members/1")]
    public async Task Mutations_RejectAnonymousTenantAndOtherLandlord(string method, string path)
    {
        var body = new
        {
            fullName = "Test member", identityCard = "999999999998", phoneNumber = "0909999998",
            newEndDate = DateTime.UtcNow.AddYears(1)
        };
        using var anonymousRequest = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(body) };
        using var anonymous = await api.Client.SendAsync(anonymousRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var tenant = await api.SendAsync(new HttpMethod(method), path, api.Token("TENANT", "101"), body);
        Assert.Equal(HttpStatusCode.Forbidden, tenant.StatusCode);
        using var other = await api.SendAsync(new HttpMethod(method), path, api.Token("LANDLORD", "2"), body);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
    }

    [Fact]
    public async Task ContractCreation_CannotUseAnotherOwnersTenant()
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/contracts", api.Token("LANDLORD", "1"),
            new { landlordId = 2, tenantId = 2, roomId = 9, monthlyRent = 2000000,
                startDate = DateTime.UtcNow, endDate = DateTime.UtcNow.AddMonths(6) });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}

public class ContractApiFixture() : ServiceApiFixture("contract-service", "RentalManagement.Services.Contract")
{
    public string Directory => directory;
    protected override async Task SeedAsync()
    {
        await using var db = new ContractDbContext(new DbContextOptionsBuilder<ContractDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory, "service.db")};Pooling=False").Options);
        await db.Database.EnsureCreatedAsync();
        for (var i = 1; i <= 6; i++)
            db.TenantProfiles.Add(new TenantProfile
            {
                Id = i, LandlordId = i % 2 == 0 ? 2 : 1, UserId = i * 101,
                FullName = $"Test tenant {i}", IdentityCard = i.ToString("D12"), PhoneNumber = $"090000000{i}"
            });
        await db.SaveChangesAsync();
        for (var i = 1; i <= 4; i++)
            db.TenancyContracts.Add(new TenancyContract
            {
                Id = i, ContractCode = $"AUTH-{i}", LandlordId = i % 2 == 0 ? 2 : 1,
                BranchId = 1, RoomId = i, TenantId = i,
                StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddMonths(6),
                MonthlyRent = 2000000, Status = "ACTIVE"
            });
        await db.SaveChangesAsync();
    }
}
