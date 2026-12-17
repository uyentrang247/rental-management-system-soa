using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class RagReadinessTests : IDisposable
{
    private readonly string dir=Path.Combine(Path.GetTempPath(),"rag-health-"+Guid.NewGuid().ToString("N"));
    private readonly RagVectorStore store;
    public RagReadinessTests() { Directory.CreateDirectory(dir);store=new RagVectorStore(Path.Combine(dir,"rag.db")); }
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();Directory.Delete(dir,true); }
    private sealed class Factory(string failure="", string[]? models=null) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(failure,models)) {Timeout=TimeSpan.FromSeconds(2)};
    }
    private sealed class Handler(string failure,string[]? models) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (request.RequestUri!.Host.Contains(failure) && failure!="") throw new HttpRequestException();
            if (failure=="timeout") return Wait(token);
            if (request.RequestUri.Host == "nvidia.test")
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("/v1/models", request.RequestUri.AbsolutePath);
                Assert.Equal("unit-test-nvidia", request.Headers.Authorization?.Parameter);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { data = new[] { new { id = NvidiaLlmClient.DefaultModel } } })
                });
            }
            if (request.RequestUri.Host=="gemini.test") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content=JsonContent.Create(new {supportedGenerationMethods=new[]{"generateContent"}}) });
            object body=request.RequestUri.AbsolutePath=="/api/tags"
                ? new {models=(models??["qwen3:1.7b","bge-m3:latest"]).Select(name=>new {name})}
                : new {status="Healthy"};
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=JsonContent.Create(body)});
        }
    }
        private static async Task<HttpResponseMessage> Wait(CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite,token);
            throw new InvalidOperationException("Unreachable");
        }
    private IConfiguration Config(string provider="Ollama") => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
        ["Llm:Provider"]=provider,["ServiceUrls:AuthService"]="http://auth.test",["ServiceUrls:ContractService"]="http://contract.test",
        ["Ollama:BaseUrl"]="http://ollama.test",["Ollama:Model"]="qwen3:1.7b",["Ollama:EmbeddingModel"]="bge-m3"
    }).Build();
    private async Task Seed(bool embedded=true) => await new DocumentIngestionService(store,
        embedded?new FullRagPipelineTests.FakeEmbeddingClient():new OfflineEmbedding(),new ConfigurationBuilder().Build())
        .IngestTextAsync(0,null,"Guide","FAQ","guide.md","## Help\nAsk the manager for help.","SYSTEM_PUBLIC","test");
    private sealed class OfflineEmbedding : IEmbeddingClient
    {
        public string ModelName=>"bge-m3";
        public Task<float[]?> EmbedAsync(string text,CancellationToken token=default)=>Task.FromResult<float[]?>(null);
        public Task<List<float[]?>> EmbedBatchAsync(IReadOnlyList<string> texts,CancellationToken token=default)=>Task.FromResult(texts.Select(_=>(float[]?)null).ToList());
    }
    private IConfiguration NvidiaConfig(string key = "unit-test-nvidia") => new ConfigurationBuilder()
        .AddConfiguration(Config("Nvidia")).AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Nvidia:ApiKey"] = key, ["Nvidia:BaseUrl"] = "https://nvidia.test/v1/"
        }).Build();

    [Fact]
    public async Task NvidiaWithoutKeyUsesLocalFallbackAndReportsDegraded()
    {
        await Seed();
        var result = await new RagReadinessHealth(store, new Factory(), NvidiaConfig("")).CheckAsync(default);
        Assert.True(result.Ready);
        Assert.Equal("Degraded", result.Status);
        Assert.Equal("NotConfigured", result.Checks["nvidiaGeneration"]);
    }

    [Fact]
    public async Task NvidiaModelMetadataCanServeWhenLocalGenerationModelIsMissing()
    {
        await Seed();
        var result = await new RagReadinessHealth(store, new Factory(models: ["bge-m3:latest"]), NvidiaConfig()).CheckAsync(default);
        Assert.True(result.Ready);
        Assert.Equal("ModelAccessible", result.Checks["nvidiaGeneration"]);
        Assert.Equal("MissingModel", result.Checks["localGeneration"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NvidiaOutageRequiresAvailableLocalFallback(bool localAvailable)
    {
        await Seed();
        var factory = new Factory("nvidia.test", localAvailable ? null : ["bge-m3:latest"]);
        var result = await new RagReadinessHealth(store, factory, NvidiaConfig()).CheckAsync(default);
        Assert.Equal(localAvailable, result.Ready);
        Assert.Equal(localAvailable ? "Degraded" : "Unhealthy", result.Status);
        Assert.Equal("Unavailable", result.Checks["nvidiaGeneration"]);
    }

    [Fact]
    public async Task CompleteMatchingVectorsAndAvailableModelsAreHealthy()
    {
        await Seed();
        var config=new ConfigurationBuilder().AddConfiguration(Config()).AddInMemoryCollection(new Dictionary<string,string?> {
            ["Ollama:EmbeddingModel"]="test-hash-embed-128" }).Build();
        var result=await new RagReadinessHealth(store,new Factory(models:["qwen3:1.7b","test-hash-embed-128:latest"]),config).CheckAsync(default);
        Assert.True(result.Ready);Assert.Equal("Healthy",result.Status);
        Assert.Equal(result.ActiveChunks,result.EmbeddedChunks);
    }
    [Fact]
    public async Task UnreadableDatabaseIsUnhealthyAndIsNotRecreated()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(Path.Combine(dir,"rag.db"));
        var result=await new RagReadinessHealth(store,new Factory(),Config()).CheckAsync(default);
        Assert.False(result.Ready);Assert.Equal("Unavailable",result.Checks["database"]);
        Assert.False(File.Exists(Path.Combine(dir,"rag.db")));
    }

    [Theory]
    [InlineData("contract.test")]
    [InlineData("auth.test")]
    [InlineData("ollama.test")]
    public async Task RequiredDependencyFailureIsNotHealthy(string failure)
    {
        await Seed();var result=await new RagReadinessHealth(store,new Factory(failure),Config()).CheckAsync(default);
        Assert.False(result.Ready);Assert.Equal("Unhealthy",result.Status);
    }
    [Fact]
    public async Task MissingGenerationModelIsNotReady()
    {
        await Seed();var result=await new RagReadinessHealth(store,new Factory(models:["bge-m3:latest"]),Config()).CheckAsync(default);
        Assert.False(result.Ready);Assert.Equal("MissingModel",result.Checks["generation"]);
    }
    [Fact]
    public async Task MissingVectorsMeansSparseFallbackRatherThanHealthy()
    {
        await Seed(false);var result=await new RagReadinessHealth(store,new Factory(),Config()).CheckAsync(default);
        Assert.True(result.Ready);Assert.Equal("Degraded",result.Status);
    }
    [Fact]
    public async Task WrongEmbeddingModelIsDegraded()
    {
        await Seed();var result=await new RagReadinessHealth(store,new Factory(),Config()).CheckAsync(default);
        Assert.True(result.Ready);Assert.Equal("Degraded",result.Status);Assert.Equal(0,result.EmbeddedChunks);
    }
    [Fact]
    public async Task CloudModelCanServeWithoutLocalOllama()
    {
        await Seed(false);
        var config=new ConfigurationBuilder().AddConfiguration(Config("Gemini")).AddInMemoryCollection(new Dictionary<string,string?> {
            ["Gemini:ApiKey"]="test-only",["Gemini:BaseUrl"]="http://gemini.test" }).Build();
        var result=await new RagReadinessHealth(store,new Factory("ollama.test"),config).CheckAsync(default);
        Assert.True(result.Ready);Assert.Equal("Degraded",result.Status);
        Assert.Equal("ModelAccessible",result.Checks["cloudGeneration"]);
    }
    [Fact]
    public async Task ProbeTimeoutIsBoundedAndDoesNotReportHealthy()
    {
        await Seed();
        var config=new ConfigurationBuilder().AddConfiguration(Config()).AddInMemoryCollection(new Dictionary<string,string?> { ["Rag:HealthProbeTimeoutSeconds"]="1" }).Build();
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var result=await new RagReadinessHealth(store,new Factory("timeout"),config).CheckAsync(default);
        Assert.False(result.Ready);Assert.True(timer.Elapsed<TimeSpan.FromSeconds(5));
    }
    [Fact]
    public async Task ConsecutiveProbesReuseShortLivedSnapshot()
    {
        await Seed();var health=new RagReadinessHealth(store,new Factory(),Config());
        Assert.Same(await health.CheckAsync(default),await health.CheckAsync(default));
    }

    [Fact]
    public async Task ExplicitCloudModeWithoutKeyCannotBorrowLocalReadiness()
    {
        await Seed();
        var config=new ConfigurationBuilder().AddConfiguration(Config("Gemini")).AddInMemoryCollection(new Dictionary<string,string?> { ["Gemini:ApiKey"]="" }).Build();
        var result=await new RagReadinessHealth(store,new Factory(),config).CheckAsync(default);
        Assert.False(result.Ready);Assert.Equal("NotConfigured",result.Checks["generation"]);
    }
    [Fact]
    public async Task CallerCanCancelHealthRequest()
    {
        using var cancellation=new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new RagReadinessHealth(store,new Factory(),Config()).CheckAsync(cancellation.Token));
    }

    [Fact]
    public async Task EmptyKnowledgeIsNotReady()
    {
        var result=await new RagReadinessHealth(store,new Factory(),Config()).CheckAsync(default);
        Assert.False(result.Ready);Assert.Equal("Unhealthy",result.Status);
    }
}
