using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class TenantScopeResolverTests
{
    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false) { BaseAddress = new Uri("http://contract.test") };
    }
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }
    private static TenantScopeResolver Resolver(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send) =>
        new(new Factory(new Handler(send)), NullLogger<TenantScopeResolver>.Instance);

    [Theory]
    [InlineData(500)]
    [InlineData(503)]
    public async Task HttpFailureIsNotNoContract(int status)
    {
        var scope=await Resolver((_,_)=>Task.FromResult(new HttpResponseMessage((HttpStatusCode)status))).ResolveAsync(3,"token",null);
        Assert.Equal("Unavailable",scope.Resolution.ToString());
        Assert.Null(scope.LandlordId);
    }

    [Fact]
    public async Task NetworkFailureIsNotNoContract()
    {
        var scope=await Resolver((_,_)=>throw new HttpRequestException()).ResolveAsync(3,"token",null);
        Assert.Equal("Unavailable",scope.Resolution.ToString());
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{\"success\":false,\"data\":[]}")]
    [InlineData("{\"success\":true,\"data\":null}")]
    public async Task BadEnvelopeIsUnavailable(string json)
    {
        var scope=await Resolver((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(json) })).ResolveAsync(3,"token",null);
        Assert.Equal("Unavailable",scope.Resolution.ToString());
    }

    [Fact]
    public async Task ConfirmedEmptyListMeansNoActiveContract()
    {
        var scope=await Resolver((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new {success=true,data=Array.Empty<object>()}) })).ResolveAsync(3,"token",null);
        Assert.Equal("NoActiveContract",scope.Resolution.ToString());
    }

    [Fact]
    public async Task MissingSelectedContractDoesNotSilentlyUseAnotherProperty()
    {
        var scope=await Resolver((r,_)=>{
            Assert.Equal("Bearer token",r.Headers.Authorization!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=JsonContent.Create(new {success=true,data=new[]{new {id=11,landlordId=2,branchId=1}}})});
        }).ResolveAsync(3,"token",99);
        Assert.Equal("ContractNotFound",scope.Resolution.ToString());
        Assert.Null(scope.ContractId);
    }

    [Theory]
    [InlineData(401,"Unauthorized")]
    [InlineData(403,"Forbidden")]
    public async Task AuthenticationFailureKeepsItsMeaning(int status,string expected)
    {
        var scope=await Resolver((_,_)=>Task.FromResult(new HttpResponseMessage((HttpStatusCode)status))).ResolveAsync(3,"token",null);
        Assert.Equal(expected,scope.Resolution.ToString());
    }
    [Fact]
    public async Task UpstreamTimeoutIsUnavailable()
    {
        var scope=await Resolver((_,_)=>throw new TaskCanceledException()).ResolveAsync(3,"token",null);
        Assert.Equal("Unavailable",scope.Resolution.ToString());
    }
    [Fact]
    public async Task MultipleContractsRequireSelectionAndPreserveSelectedOwnership()
    {
        var resolver=Resolver((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new {success=true,
            data=new[]{new {id=11,landlordId=2,branchId=1},new {id=12,landlordId=5,branchId=6}}}) }));
        Assert.Equal("Ambiguous",(await resolver.ResolveAsync(3,"token",null)).Resolution.ToString());
        var selected=await resolver.ResolveAsync(3,"token",12);
        Assert.Equal(12,selected.ContractId);Assert.Equal(5,selected.LandlordId);Assert.Equal(6,selected.BranchId);
    }

    [Fact]
    public async Task CallerCancellationIsPropagated()
    {
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Resolver((_,_)=>throw new TaskCanceledException()).ResolveAsync(3,"token",null,cancellation.Token));
    }
}
