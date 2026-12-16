using Microsoft.Extensions.Configuration;
using System.Text.Json;
using RentalManagement.Services.Rag;
using RentalManagement.Services.Rag.Models;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class GroundedContextTests
{
    [Theory]
    [InlineData(700)]
    [InlineData(1100)]
    public void ContextPreservesEntireChildIncludingTrailingConditions(int parentLimit)
    {
        var text = new string('x', 1200) + " Phí 80.000 VNĐ/xe/tháng; miễn phí xe đạp.";
        var items = JsonSerializer.SerializeToElement(OllamaClient.BuildContextPayload([Chunk("a", text)], maxChars: parentLimit));
        Assert.Equal(text, items[0].GetProperty("text").GetString());
    }

    [Fact]
    public void DefaultContextIncludesEvidenceAtRanksThreeAndFour()
    {
        var chunks = Enumerable.Range(1, 4).Select(i => Chunk($"c{i}", $"Điều {i}")).ToArray();
        var items = JsonSerializer.SerializeToElement(OllamaClient.BuildContextPayload(chunks));
        Assert.Equal(4, items.GetArrayLength());
        Assert.Equal("c4", items[3].GetProperty("chunk_id").GetString());
    }

    [Fact]
    public void ParentMustContainTheEntireCitedChild()
    {
        var items = JsonSerializer.SerializeToElement(OllamaClient.BuildContextPayload(
            [Chunk("a", "Phí 80.000 VNĐ/xe/tháng", "Phần đầu đã bị rút gọn") ]));
        Assert.Equal("Phí 80.000 VNĐ/xe/tháng", items[0].GetProperty("text").GetString());
    }

    [Fact]
    public void CompleteParentRetainsExceptions()
    {
        var parent = "Điều 2. Phí 80.000 VNĐ/xe/tháng. Miễn phí xe đạp.";
        var items = JsonSerializer.SerializeToElement(OllamaClient.BuildContextPayload(
            [Chunk("a", "Phí 80.000 VNĐ/xe/tháng", parent)]));
        Assert.Equal(parent, items[0].GetProperty("text").GetString());
    }

    [Fact]
    public void LegacyParentAtOldTruncationCapDoesNotReplaceCompleteChild()
    {
        var child = "Phí 80.000 VNĐ/xe/tháng.";
        var legacy = child + new string('x', 2600 - child.Length);
        var items = JsonSerializer.SerializeToElement(OllamaClient.BuildContextPayload([Chunk("a", child, legacy)]));
        Assert.Equal(child, items[0].GetProperty("text").GetString());
    }

    [Fact]
    public void LargeSectionsDoNotStoreCroppedParents()
    {
        var source = "## Điều 2. Chính sách\n" + string.Join("\n\n", Enumerable.Range(0, 30)
            .Select(i => $"Khoản {i}: " + new string('x', 180))) + "\nNgoại lệ cuối: miễn phí xe đạp.";
        var chunks = RentalManagement.Services.Rag.Services.TextChunker.Chunk(source, "Nội quy");
        Assert.NotEmpty(chunks);
        Assert.All(chunks, c => Assert.True(c.ParentContent.Length == 0 ||
            c.ParentContent.EndsWith("Ngoại lệ cuối: miễn phí xe đạp.", StringComparison.Ordinal)));
    }

    [Fact]
    public void DuplicateKeysDoNotCrowdOutOtherEvidence()
    {
        var items = JsonSerializer.SerializeToElement(OllamaClient.BuildContextPayload(
            [Chunk("a", "A"), Chunk("a", "A"), Chunk("b", "B"), Chunk("c", "C"), Chunk("d", "D")]));
        Assert.Equal(4, items.GetArrayLength());
        Assert.Equal("d", items[3].GetProperty("chunk_id").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProvidersSendFullEvidenceInActualHttpPayload(bool gemini)
    {
        var text = new string('x', 1600) + " Chỉ thu 80.000 VNĐ/xe/tháng; xe đạp miễn phí.";
        using var http = new HttpClient(new CaptureHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var serializedContext = gemini
                ? body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!
                : body.RootElement.GetProperty("prompt").GetString()!.Replace("/no_think\n", "");
            using var prompt = JsonDocument.Parse(serializedContext);
            var chunks = prompt.RootElement.GetProperty("chunks");
            Assert.Equal(4, chunks.GetArrayLength());
            Assert.Equal(text, chunks[3].GetProperty("text").GetString());
            if (!gemini)
                Assert.True(body.RootElement.GetProperty("options").GetProperty("num_ctx").GetInt32()
                    >= System.Text.Encoding.UTF8.GetByteCount(serializedContext) + 1024);
            var answer = JsonSerializer.Serialize(new { supported = true, answer = "Nguồn đầy đủ", cited_chunk_ids = new[] { "c4" } });
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = gemini ? System.Net.Http.Json.JsonContent.Create(new
                {
                    candidates = new[] { new { content = new { parts = new[] { new { text = answer } } } } }
                }) : System.Net.Http.Json.JsonContent.Create(new { response = answer })
            };
        })) { BaseAddress = new Uri("http://model.test") };
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Gemini:ApiKey"] = "unit-test-key" }).Build();
        RentalManagement.Services.Rag.Services.ILlmGenerator generator = gemini
            ? new RentalManagement.Services.Rag.Services.GeminiLlmClient(http, config) : new OllamaClient(http, config);
        var chunks = Enumerable.Range(1, 4).Select(i => Chunk($"c{i}", text)).ToArray();
        var result = await generator.GenerateGroundedAsync("Phí bao nhiêu?", chunks, null, default);
        Assert.True(result.Supported);
    }

    [Fact]
    public async Task OversizedEvidenceFailsBeforeSendingRatherThanTruncating()
    {
        using var http = new HttpClient(new CaptureHandler(_ => throw new Exception("Must not send")))
            { BaseAddress = new Uri("http://model.test") };
        await Assert.ThrowsAsync<NotSupportedException>(() => new OllamaClient(http,
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()).GenerateGroundedAsync(
                "Phí?", [Chunk("a", new string('x', 40000))], null, default));
    }

    [Fact]
    public async Task DefaultLocalModelUsesBenchmarkedInstructVariant()
    {
        const string model = "qwen3:4b-instruct-2507-q4_K_M";
        using var http = new HttpClient(new CaptureHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(model, body.RootElement.GetProperty("model").GetString());
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(new { response = "{\"supported\":false,\"answer\":\"\",\"cited_chunk_ids\":[]}" })
            };
        })) { BaseAddress = new Uri("http://model.test") };
        var client = new OllamaClient(http, new ConfigurationBuilder().Build());
        Assert.Equal($"Ollama({model})", client.ProviderName);
        await client.GenerateGroundedAsync("Hỏi?", [Chunk("a", "Nguồn")], null, default);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    [InlineData(-1)]
    public async Task ConfiguredGpuLayerCountIsSentToOllama(int gpuLayers)
    {
        using var http = new HttpClient(new CaptureHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(gpuLayers, body.RootElement.GetProperty("options").GetProperty("num_gpu").GetInt32());
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(new { response = "{\"supported\":false,\"answer\":\"\",\"cited_chunk_ids\":[]}" })
            };
        })) { BaseAddress = new Uri("http://model.test") };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Ollama:GpuLayers"] = gpuLayers.ToString(System.Globalization.CultureInfo.InvariantCulture) }).Build();
        await new OllamaClient(http, config).GenerateGroundedAsync("Hỏi?", [Chunk("a", "Nguồn")], null, default);
    }

    private sealed class CaptureHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request);
    }

    internal static RetrievedChunk Chunk(string key, string text, string parent = "") => new(
        new KnowledgeChunk(1, key, 1, 1, 1, "NOI_QUY", "Nội quy", "policy.md", "Điều 2", "2", 1,
            0, text, text, parent, 320, "test", 0, null, true), 1, 1, 1, 1, 1, 1);
}
