using System.Net;
using RentalManagement.Tests;
using Xunit;

namespace RentalManagement.Services.Commerce.Tests;

public class ContractTokenForwardingTests(CommerceForwardingFixture api) : IClassFixture<CommerceForwardingFixture>
{
    [Fact]
    public async Task ContractLookup_ForwardsEachCallersOwnToken()
    {
        var tokens = new[] { api.Token("TENANT", "101"), api.Token("TENANT", "202") };
        foreach (var token in tokens)
        {
            using var response = await api.SendAsync(HttpMethod.Get, "/api/commerce/contracts", token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Equal(tokens.Select(token => "Bearer " + token), api.ForwardedTokens.ToArray());
    }
}

public sealed class CommerceForwardingFixture() : ContractStubFixture("commerce-service", "RentalManagement.Services.Commerce");
