using System.Net.Http.Json;
using System.Text.Json;
using RentalManagement.Services.Rag.Data;

namespace RentalManagement.Services.Rag.Services;

public record RagReadinessReport(string Service, string Status, bool Ready,
    IReadOnlyDictionary<string,string> Checks, int ActiveDocuments, int ActiveChunks, int EmbeddedChunks);

/// <summary>Bounded metadata probes, no text generation or tenant credentials. Cache limits probe traffic.</summary>
public sealed class RagReadinessHealth(RagVectorStore store,IHttpClientFactory clients,IConfiguration configuration)
{
    private readonly SemaphoreSlim gate=new(1,1);
    private RagReadinessReport? cached;
    private DateTimeOffset expires;

    public async Task<RagReadinessReport> CheckAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (cached is not null && DateTimeOffset.UtcNow<expires) return cached;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Rag:HealthProbeTimeoutSeconds", 3), 1, 5)));
            var token=timeout.Token;
            var auth=ProbeEndpoint("ServiceUrls:AuthService","http://localhost:5001",token);
            var contract=ProbeEndpoint("ServiceUrls:ContractService","http://localhost:5003",token);
            var models=OllamaModels(token);
            var mode=(configuration["Llm:Provider"]??"Auto").Trim().ToLowerInvariant();
            var key=(configuration["Gemini:ApiKey"]??Environment.GetEnvironmentVariable("GEMINI_API_KEY")??"").Trim();
            var gemini=(mode is "auto" or "gemini") && key.Length>0 ? ProbeGemini(key,token) : Task.FromResult(false);
            var nvidiaConfigured = NvidiaLlmClient.ResolveApiKey(configuration).Length > 0;
            var nvidia = (mode is "auto" or "nvidia") && nvidiaConfigured ? ProbeNvidia(token) : Task.FromResult(false);
            int documents=0,chunks=0,embedded=0;
            var database="Available";
            try
            {
                var stats=store.GetReadinessStats(configuration["Ollama:EmbeddingModel"]??"bge-m3");
                documents=stats.ActiveDocuments;chunks=stats.ActiveChunks;embedded=stats.EmbeddedChunks;
            }
            catch (Microsoft.Data.Sqlite.SqliteException) { database="Unavailable"; }
            await Task.WhenAll(auth,contract,models,gemini,nvidia);
            cancellationToken.ThrowIfCancellationRequested();
            var installed=await models;
            bool HasModel(string name)=>installed?.Any(n=>string.Equals(WithoutLatest(n),WithoutLatest(name),StringComparison.OrdinalIgnoreCase))==true;
            var local=HasModel(configuration["Ollama:Model"]??"qwen3:1.7b");
            var nvidiaOk = await nvidia;
            var geminiOk = await gemini;
            var cloud=mode=="nvidia" ? nvidiaOk : mode=="gemini" ? geminiOk : (nvidiaOk || geminiOk);
            var anyCloudConfigured = nvidiaConfigured || key.Length > 0;
            var generation=mode switch {"ollama"=>local,"gemini"=>cloud,"auto"=>local||cloud,"nvidia"=>local||cloud,_=>false};
            var embedding=HasModel(configuration["Ollama:EmbeddingModel"]??"bge-m3");
            var generationFailure=mode switch {
                "nvidia" => nvidiaConfigured?"Unavailable":"NotConfigured",
                "gemini" => key.Length==0?"NotConfigured":"Unavailable",
                "ollama" => installed is null?"Unavailable":"MissingModel",
                "auto" => anyCloudConfigured||installed is null?"Unavailable":"MissingModel",
                _ => "InvalidConfiguration"
            };
            var checks=new Dictionary<string,string> {
                ["database"]=database,["knowledge"]=chunks>0?"Available":"Empty",
                ["auth"]=await auth?"Reachable":"Unavailable",["contract"]=await contract?"Reachable":"Unavailable",
                ["generation"]=generation?"Available":generationFailure,
                ["generationProbe"]="ModelMetadataOnly",
                ["localGeneration"]=local?"ModelAvailable":installed is null?"Unavailable":"MissingModel",
                ["nvidiaGeneration"]=mode is not ("auto" or "nvidia")?"NotUsed":!nvidiaConfigured?"NotConfigured":nvidiaOk?"ModelAccessible":"Unavailable",
                ["cloudGeneration"]=mode=="nvidia"?(!nvidiaConfigured?"NotConfigured":nvidiaOk?"ModelAccessible":"Unavailable"):mode=="ollama"?"NotUsed":mode=="gemini"?(key.Length==0?"NotConfigured":geminiOk?"ModelAccessible":"Unavailable"):(!anyCloudConfigured?"NotConfigured":cloud?"ModelAccessible":"Unavailable"),
                ["embedding"]=embedding?"ModelAvailable":"Unavailable",
                ["vectorCoverage"]=chunks>0&&embedded==chunks?"Complete":"SparseFallback"
            };
            var ready=database=="Available"&&chunks>0&&await auth&&await contract&&generation;
            var status=!ready?"Unhealthy":!embedding||embedded<chunks||(mode=="auto"&&anyCloudConfigured&&!cloud)||(mode=="nvidia"&&!cloud)?"Degraded":"Healthy";
            cached=new("rag-service",status,ready,checks,documents,chunks,embedded);
            expires=DateTimeOffset.UtcNow.AddSeconds(5);
            return cached;
        }
        finally { gate.Release(); }
    }

    private static string WithoutLatest(string name)=>name.EndsWith(":latest",StringComparison.OrdinalIgnoreCase)?name[..^7]:name;
    private async Task<bool> ProbeEndpoint(string setting,string fallback,CancellationToken token)
    {
        try
        {
            using var response=await clients.CreateClient("RagHealth").GetAsync(new Uri(new Uri(configuration[setting]??fallback),"/api/health"),token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when(e is HttpRequestException or OperationCanceledException or UriFormatException) { return false; }
    }
    private async Task<List<string>?> OllamaModels(CancellationToken token)
    {
        try
        {
            using var response=await clients.CreateClient("RagHealth").GetAsync(new Uri(new Uri(configuration["Ollama:BaseUrl"]??"http://127.0.0.1:11434"),"/api/tags"),token);
            if(!response.IsSuccessStatusCode) return null;
            var body=await response.Content.ReadFromJsonAsync<JsonElement>(token);
            return body.GetProperty("models").EnumerateArray().Select(m=>m.GetProperty("name").GetString()??"").ToList();
        }
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or UriFormatException) {return null;}
    }
    private async Task<bool> ProbeNvidia(CancellationToken token)
    {
        try
        {
            var endpoint = new Uri((configuration["Nvidia:BaseUrl"] ?? "https://integrate.api.nvidia.com/v1/").TrimEnd('/') + "/");
            if (endpoint.Scheme != "https") return false;
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint, "models"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", NvidiaLlmClient.ResolveApiKey(configuration));
            using var response = await clients.CreateClient("NvidiaHealth").SendAsync(request, token);
            if (!response.IsSuccessStatusCode) return false;
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(token);
            var model = configuration["Nvidia:Model"] ?? NvidiaLlmClient.DefaultModel;
            return body.GetProperty("data").EnumerateArray().Any(m => m.GetProperty("id").GetString() == model);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException
            or KeyNotFoundException or InvalidOperationException or FormatException) { return false; }
    }
    private async Task<bool> ProbeGemini(string key,CancellationToken token)
    {
        try
        {
            var model=configuration["Gemini:Model"]??"gemini-3.5-flash-lite";
            var url=new Uri(new Uri(configuration["Gemini:BaseUrl"]??"https://generativelanguage.googleapis.com"),"/v1beta/models/"+Uri.EscapeDataString(model));
            using var request=new HttpRequestMessage(HttpMethod.Get,url);
            request.Headers.Add("x-goog-api-key",key);
            using var response=await clients.CreateClient("RagHealth").SendAsync(request,token);
            if(!response.IsSuccessStatusCode) return false;
            var body=await response.Content.ReadFromJsonAsync<JsonElement>(token);
            return body.GetProperty("supportedGenerationMethods").EnumerateArray().Any(m=>m.GetString()=="generateContent");
        }
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or UriFormatException) {return false;}
    }
}
