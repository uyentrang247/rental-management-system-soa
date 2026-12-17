using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class NvidiaLlmTests
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => respond(request, token);
    }
    private static IConfiguration Config(string key = "") => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Llm:Provider"] = "Nvidia", ["Nvidia:ApiKey"] = key, ["Gemini:ApiKey"] = "unit-test-gemini"
    }).Build();
    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) =>
        new(new Handler(respond)) { BaseAddress = new Uri("https://model.test/v1/") };
    private static HttpResponseMessage LocalAnswer() => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new { response = "{\"supported\":false,\"answer\":\"\",\"cited_chunk_ids\":[]}" })
    };
    [Fact]
    public async Task NvidiaModeWithoutKeyNeverCallsGemini()
    {
        var config = Config();
        using var gemini = Client((_, _) => throw new Exception("Nvidia mode must not send data to Gemini"));
        var localCalls = 0;
        using var local = Client((_, _) => { localCalls++; return Task.FromResult(LocalAnswer()); });
        var composite = new CompositeLlmClient(new GeminiLlmClient(gemini, config), new OllamaClient(local, config), config,
            NullLogger<CompositeLlmClient>.Instance);
        await composite.GenerateGroundedAsync("Hỏi?", [GroundedContextTests.Chunk("a", "Nguồn")], null, default);
        Assert.Equal(1, localCalls);
    }
    private static HttpResponseMessage CloudAnswer(string json, string reason = "stop") => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new { choices = new[] { new { finish_reason = reason, message = new { content = json } } } })
    };
    private const string Refusal = "{\"supported\":false,\"answer\":\"\",\"cited_chunk_ids\":[]}";
    private CompositeLlmClient Composite(IConfiguration config, HttpClient cloud, HttpClient local)
    {
        var unusedGemini = Client((_, _) => throw new Exception("Gemini must not be called"));
        return new(new GeminiLlmClient(unusedGemini, config), new OllamaClient(local, config), config,
            NullLogger<CompositeLlmClient>.Instance, new NvidiaLlmClient(cloud, config));
    }

    [Fact]
    public async Task SendsBearerSchemaScopedContextAndDisablesThinking()
    {
        var text = new string('x', 1200) + " Phí 80.000 VNĐ/xe/tháng; miễn phí xe đạp.";
        using var cloud = Client(async (request, _) =>
        {
            Assert.Equal("/v1/chat/completions", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("unit-test-nvidia", request.Headers.Authorization.Parameter);
            Assert.DoesNotContain("unit-test-nvidia", request.RequestUri.ToString());
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(NvidiaLlmClient.DefaultModel, body.RootElement.GetProperty("model").GetString());
            Assert.False(body.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
            Assert.Equal("json_schema", body.RootElement.GetProperty("response_format").GetProperty("type").GetString());
            using var payload = JsonDocument.Parse(body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            Assert.Equal(text, payload.RootElement.GetProperty("chunks")[0].GetProperty("text").GetString());
            return CloudAnswer("{\"supported\":true,\"answer\":\"Phí đúng nguồn\",\"cited_chunk_ids\":[\"a\"]}");
        });
        var result = await new NvidiaLlmClient(cloud, Config("unit-test-nvidia")).GenerateGroundedAsync("Phí?",
            [GroundedContextTests.Chunk("a", text)], null, default);
        Assert.True(result.Supported);
        Assert.Equal("a", Assert.Single(result.CitedChunkIds));
    }

    [Fact]
    public async Task ExtractiveModeReturnsOnlyActualCitedChildEvidence()
    {
        const string source = "Tiền nước: 18.000 VNĐ/m³; tối thiểu tính phí 2 m³/phòng/tháng.";
        using var cloud = Client((_, _) => Task.FromResult(CloudAnswer(
            "{\"supported\":true,\"answer\":\"Tên sai; phải sử dụng tối thiểu 2 m³\",\"cited_chunk_ids\":[\"a\"]}")));
        var config = new ConfigurationBuilder().AddConfiguration(Config("test-key"))
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Nvidia:ExtractiveAnswers"] = "true" }).Build();
        var result = await new NvidiaLlmClient(cloud, config).GenerateGroundedAsync("Nước tính sao?",
            [GroundedContextTests.Chunk("a", source), GroundedContextTests.Chunk("b", "Không được lấy nguồn không dẫn")], null, default);
        Assert.Equal(source, result.Answer);
        Assert.Equal("a", Assert.Single(result.CitedChunkIds));
    }

    [Theory]
    [InlineData(true, "unknown")]
    [InlineData(false, "a")]
    public async Task ExtractiveModeDoesNotPromoteMissingOrInvalidEvidence(bool supported, string citation)
    {
        using var cloud = Client((_, _) => Task.FromResult(CloudAnswer(JsonSerializer.Serialize(
            new { supported, answer = "Không có quy định ưu đãi", cited_chunk_ids = new[] { citation } }))));
        var config = new ConfigurationBuilder().AddConfiguration(Config("test-key"))
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Nvidia:ExtractiveAnswers"] = "true" }).Build();
        var result = await new NvidiaLlmClient(cloud, config).GenerateGroundedAsync("Có ưu đãi không?",
            [GroundedContextTests.Chunk("a", "Biểu phí thông thường")], null, default);
        Assert.False(result.Supported);
        Assert.Empty(result.Answer);
        Assert.Empty(result.CitedChunkIds);
    }

    [Fact]
    public async Task ReasoningAndOutputBudgetsAreExplicitlyConfigurable()
    {
        using var cloud = Client(async (request, _) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.True(body.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
            Assert.Equal(256, body.RootElement.GetProperty("reasoning_budget").GetInt32());
            Assert.Equal(1024, body.RootElement.GetProperty("max_tokens").GetInt32());
            return CloudAnswer(Refusal);
        });
        var config = new ConfigurationBuilder().AddConfiguration(Config("unit-test-nvidia"))
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Nvidia:EnableThinking"] = "true", ["Nvidia:ReasoningBudget"] = "256", ["Nvidia:MaxOutputTokens"] = "1024"
            }).Build();
        await new NvidiaLlmClient(cloud, config).GenerateGroundedAsync("Hỏi?", [GroundedContextTests.Chunk("a", "Nguồn")], null, default);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task HttpFailureFallsBackExactlyOnceWithoutTryingGemini(int status)
    {
        using var cloud = Client((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)));
        var localCalls = 0;
        using var local = Client((_, _) => { localCalls++; return Task.FromResult(LocalAnswer()); });
        await Composite(Config("unit-test-nvidia"), cloud, local).GenerateGroundedAsync("Hỏi?", [GroundedContextTests.Chunk("a", "Nguồn")], null, default);
        Assert.Equal(1, localCalls);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("{\"supported\":true,\"answer\":\"Thiếu nguồn\",\"cited_chunk_ids\":[]}")]
    public async Task InvalidCloudAnswerFallsBack(string json)
    {
        using var cloud = Client((_, _) => Task.FromResult(CloudAnswer(json)));
        var localCalls = 0;
        using var local = Client((_, _) => { localCalls++; return Task.FromResult(LocalAnswer()); });
        await Composite(Config("unit-test-nvidia"), cloud, local).GenerateGroundedAsync("Hỏi?", [GroundedContextTests.Chunk("a", "Nguồn")], null, default);
        Assert.Equal(1, localCalls);
    }

    [Theory]
    [InlineData("length")]
    [InlineData("content_filter")]
    public async Task IncompleteGenerationFallsBack(string reason)
    {
        using var cloud = Client((_, _) => Task.FromResult(CloudAnswer(Refusal, reason)));
        var localCalls = 0;
        using var local = Client((_, _) => { localCalls++; return Task.FromResult(LocalAnswer()); });
        await Composite(Config("unit-test-nvidia"), cloud, local).GenerateGroundedAsync("Hỏi?", [GroundedContextTests.Chunk("a", "Nguồn")], null, default);
        Assert.Equal(1, localCalls);
    }

    [Fact]
    public async Task ValidRefusalDoesNotCallFallback()
    {
        using var cloud = Client((_, _) => Task.FromResult(CloudAnswer(Refusal)));
        using var local = Client((_, _) => throw new Exception("Valid refusal must not be retried"));
        var result = await Composite(Config("unit-test-nvidia"), cloud, local).GenerateGroundedAsync("Thiếu chính sách?",
            [GroundedContextTests.Chunk("a", "Nguồn")], null, default);
        Assert.False(result.Supported);
    }

    [Fact]
    public async Task RefusalDoesNotExposeExplanatoryTextOrIrrelevantCitations()
    {
        using var cloud = Client((_, _) => Task.FromResult(CloudAnswer(
            "{\"supported\":false,\"answer\":\"Nguồn không đề cập\",\"cited_chunk_ids\":[\"a\"]}")));
        var result = await new NvidiaLlmClient(cloud, Config("unit-test-nvidia")).GenerateGroundedAsync(
            "Có giảm phí Wi-Fi không?", [GroundedContextTests.Chunk("a", "Hướng dẫn đặt hàng")], null, default);
        Assert.False(result.Supported);
        Assert.Empty(result.Answer);
        Assert.Empty(result.CitedChunkIds);
    }

    [Fact]
    public async Task CloudTimeoutFallsBackButCallerCancellationDoesNot()
    {
        using var cloud = Client((_, _) => throw new TaskCanceledException("provider timeout"));
        var localCalls = 0;
        using var local = Client((_, _) => { localCalls++; return Task.FromResult(LocalAnswer()); });
        var composite = Composite(Config("unit-test-nvidia"), cloud, local);
        await composite.GenerateGroundedAsync("Hỏi?", [GroundedContextTests.Chunk("a", "Nguồn")], null, default);
        Assert.Equal(1, localCalls);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => composite.GenerateGroundedAsync("Hỏi?",
            [GroundedContextTests.Chunk("a", "Nguồn")], null, cancelled.Token));
        Assert.Equal(1, localCalls);
    }

    [Fact]
    public async Task LocalFailureRemainsAnErrorInsteadOfInventingAnswer()
    {
        using var cloud = Client((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var local = Client((_, _) => throw new HttpRequestException("local offline"));
        await Assert.ThrowsAsync<HttpRequestException>(() => Composite(Config("unit-test-nvidia"), cloud, local)
            .GenerateGroundedAsync("Hỏi?", [GroundedContextTests.Chunk("a", "Nguồn")], null, default));
    }

    [Fact]
    public async Task AutoModeUsesNvidiaThenGeminiThenOllama()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Llm:Provider"] = "Auto", ["Nvidia:ApiKey"] = "unit-test-nvidia", ["Gemini:ApiKey"] = "unit-test-gemini"
        }).Build();
        var nvidiaCalls = 0;
        var geminiCalls = 0;
        var localCalls = 0;
        using var nvidia = Client((_, _) => { nvidiaCalls++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); });
        using var gemini = Client((_, _) =>
        {
            geminiCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    candidates = new[]
                    {
                        new { content = new { parts = new[] { new { text = "{\"supported\":true,\"answer\":\"Trả lời từ Gemini\",\"cited_chunk_ids\":[\"a\"]}" } } } }
                    }
                })
            });
        });
        using var local = Client((_, _) => { localCalls++; return Task.FromResult(LocalAnswer()); });
        var composite = new CompositeLlmClient(new GeminiLlmClient(gemini, config), new OllamaClient(local, config), config,
            NullLogger<CompositeLlmClient>.Instance, new NvidiaLlmClient(nvidia, config));
        var result = await composite.GenerateGroundedAsync("Hỏi?", [GroundedContextTests.Chunk("a", "Nguồn")], null, default);
        Assert.Equal(1, nvidiaCalls);
        Assert.Equal(1, geminiCalls);
        Assert.Equal(0, localCalls);
        Assert.True(result.Supported);
    }

}
