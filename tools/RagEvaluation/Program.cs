using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RentalManagement.Services.Rag;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Evaluation;
using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;

Console.OutputEncoding = Encoding.UTF8;
if (!args.Contains("--run"))
{
    Console.WriteLine("--run [--ablation] [--generate] [--force-llm] [--provider Ollama|Nvidia] : defaults to local Ollama; Nvidia explicitly sends sample context to cloud. Isolated corpus and reports under LOCALAPPDATA/RentalSystem/rag-evaluation.");
    return;
}
var root = new DirectoryInfo(AppContext.BaseDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "RentalSystem.slnx"))) root = root.Parent;
if (root is null) throw new InvalidOperationException("Repository not found.");
var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
var datasetPath = Path.Combine(root.FullName, "tools/RagEvaluation/dataset.json");
var datasetOption = Array.IndexOf(args, "--dataset");
if (datasetOption >= 0)
{
    if (datasetOption + 1 >= args.Length) throw new ArgumentException("--dataset requires a JSON file path.");
    datasetPath = Path.GetFullPath(args[datasetOption + 1]);
}
var cases = JsonSerializer.Deserialize<List<GoldenCase>>(await File.ReadAllTextAsync(datasetPath), jsonOptions)!;
var caseOption = Array.IndexOf(args, "--cases");
if (caseOption >= 0)
{
    if (caseOption + 1 >= args.Length) throw new ArgumentException("--cases requires comma-separated case IDs.");
    var selected = args[caseOption + 1].Split(',').ToHashSet(StringComparer.Ordinal);
    if (selected.Any(id => cases.All(c => c.Id != id))) throw new ArgumentException("Unknown case ID.");
    cases = cases.Where(c => selected.Contains(c.Id)).ToList();
}
var configBuilder = new ConfigurationBuilder().AddJsonFile(Path.Combine(root.FullName, "services/rag-service/appsettings.json"));
var providerOption = Array.IndexOf(args, "--provider");
var provider = providerOption < 0 ? "Ollama" : providerOption + 1 < args.Length ? args[providerOption + 1] : "";
if (!new[] { "Ollama", "Nvidia" }.Contains(provider, StringComparer.OrdinalIgnoreCase))
    throw new ArgumentException("--provider must be Ollama or Nvidia.");
var useNvidia = provider.Equals("Nvidia", StringComparison.OrdinalIgnoreCase);
if (useNvidia)
    configBuilder.AddUserSecrets(typeof(NvidiaLlmClient).Assembly, optional: true).AddEnvironmentVariables();
var modelOption = Array.IndexOf(args, "--model");
if (modelOption >= 0)
{
    if (modelOption + 1 >= args.Length || string.IsNullOrWhiteSpace(args[modelOption + 1]))
        throw new ArgumentException("--model requires a model ID for the selected provider.");
    configBuilder.AddInMemoryCollection(new Dictionary<string, string?> { [useNvidia ? "Nvidia:Model" : "Ollama:Model"] = args[modelOption + 1] });
}
var gpuOption = Array.IndexOf(args, "--gpu-layers");
if (gpuOption >= 0)
{
    if (gpuOption + 1 >= args.Length || !int.TryParse(args[gpuOption + 1], out var layers) || layers < -1 || layers > 999)
        throw new ArgumentException("--gpu-layers requires -1 (auto), 0 (CPU), or a positive layer count up to 999.");
    configBuilder.AddInMemoryCollection(new Dictionary<string, string?> { ["Ollama:GpuLayers"] = args[gpuOption + 1] });
}
var config = configBuilder.Build();
using var nvidiaHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
{
    BaseAddress = new Uri((config["Nvidia:BaseUrl"] ?? "https://integrate.api.nvidia.com/v1/").TrimEnd('/') + "/"),
    Timeout = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("Nvidia:TimeoutSeconds", 25), 1, 120))
};
var nvidiaGenerator = new NvidiaLlmClient(nvidiaHttp, config);
if (useNvidia && !nvidiaGenerator.IsConfigured)
    throw new InvalidOperationException("NVIDIA key missing in User Secrets/environment. No cloud requests sent.");
var generationClock = Stopwatch.StartNew();
long lastCloudRequestMs = -2000;
Dictionary<string, JsonElement>? referenceCases = null;
var referenceOption = Array.IndexOf(args, "--reference-run");
if (referenceOption >= 0)
{
    if (referenceOption + 1 >= args.Length) throw new ArgumentException("--reference-run requires a run directory.");
    var referenceDir = Path.GetFullPath(args[referenceOption + 1]);
    using var referenceSummary = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(referenceDir, "summary.json")));
    var datasetHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(datasetPath)));
    if (referenceSummary.RootElement.GetProperty("datasetSha256").GetString() != datasetHash)
        throw new InvalidDataException("Reference dataset differs; not a controlled comparison.");
    using var referenceData = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(referenceDir, "cases.json")));
    referenceCases = referenceData.RootElement.EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!, c => c.Clone());
}
var endpoint = new Uri(config["Ollama:BaseUrl"] ?? "http://127.0.0.1:11434");
if (!endpoint.IsLoopback) throw new InvalidOperationException("Embedding endpoint must be local. Cloud generation requires explicit --provider Nvidia.");
using var http = new HttpClient { BaseAddress = endpoint, Timeout = TimeSpan.FromMinutes(3) };
using var tagsResponse = await http.GetAsync("/api/tags");
tagsResponse.EnsureSuccessStatusCode();
var tags = await tagsResponse.Content.ReadAsStringAsync();
var embedding = new OllamaEmbeddingClient(http, config, NullLogger<OllamaEmbeddingClient>.Instance);
var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RentalSystem", "rag-evaluation", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
Directory.CreateDirectory(output);
Console.WriteLine("OUTPUT " + output);
await File.WriteAllTextAsync(Path.Combine(output, "models.json"), tags);
var configurations = new List<(ChunkingStrategy Strategy, double Overlap, RetrievalMode Mode)>
{
    (ChunkingStrategy.StructureAware, .15, RetrievalMode.HybridRrf)
};
if (args.Contains("--ablation")) configurations.AddRange([
    (ChunkingStrategy.FixedSize, .15, RetrievalMode.HybridRrf),
    (ChunkingStrategy.Recursive, .15, RetrievalMode.HybridRrf),
    (ChunkingStrategy.StructureAware, .15, RetrievalMode.SparseBm25),
    (ChunkingStrategy.StructureAware, .15, RetrievalMode.DenseVector)
]);
// Warm the same query embeddings before every configuration is measured; otherwise later
// configurations would inherit the static cache and appear spuriously faster.
var queryWarmup = Stopwatch.StartNew();
foreach (var item in cases)
    if (await embedding.EmbedAsync(QueryRouter.Route(item.Question).EffectiveQuery) is not { Length: > 0 })
        throw new InvalidOperationException("Query embedding unavailable; evaluation aborted.");
queryWarmup.Stop();
var rows = new List<CaseResult>();
var corpora = new List<object>();
foreach (var experiment in configurations)
{
    var label = $"{experiment.Strategy}-{experiment.Mode}";
    var experimentConfig = new ConfigurationBuilder().AddConfiguration(config).AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Rag:ChunkMaxTokens"] = "320",
        ["Rag:ChunkOverlapRatio"] = experiment.Overlap.ToString(System.Globalization.CultureInfo.InvariantCulture)
    }).Build();
    var store = new RagVectorStore(Path.Combine(output, label + ".db"));
    var ingestion = new DocumentIngestionService(store, embedding, experimentConfig);
    foreach (var file in new[] { "huong-dan-cong-khach-thue.md", "noi-quy-nha-tro-mau.md" })
    {
        var path = Path.Combine(root.FullName, "services/rag-service/Knowledge", file);
        var content = await File.ReadAllTextAsync(path);
        await ingestion.IngestTextAsync(9001, 9001, file, file.StartsWith("faq") ? "HUONG_DAN_HE_THONG" : "NOI_QUY",
            file, content, "TENANT_BRANCH", "evaluation", "2026-01-01", experiment.Strategy);
        corpora.Add(new { label, file, sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))) });
    }
    var corpus = store.GetAccessibleChunks(9001, 9001);
    if (corpus.Any(c => c.Embedding is not { Length: > 0 }))
        throw new InvalidOperationException("Incomplete real embeddings. Evaluation aborted rather than reporting sparse fallback as dense retrieval.");
    var retriever = new HybridRetriever(store, embedding, experimentConfig);
    foreach (var item in cases)
    {
        var route = QueryRouter.Route(item.Question);
        // Deliberately evaluate raw retrieval for every question, separately from router decisions.
        var watch = Stopwatch.StartNew();
        var (retrieved, effectiveMode) = await retriever.RetrieveAsync(route.EffectiveQuery, 9001, 9001, topK: 5, candidatePool: 15, mode: experiment.Mode);
        var ms = watch.Elapsed.TotalMilliseconds;
        if (experiment.Mode != RetrievalMode.SparseBm25 && !effectiveMode.Contains("Dense", StringComparison.OrdinalIgnoreCase) && !effectiveMode.Contains("Hybrid", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Dense query embedding unavailable; experiment aborted.");
        var relevantIds = corpus.Where(c => item.Evidence.Any(e => Matches(c, e))).Select(c => c.ChunkKey).ToArray();
        if (item.Answerable && (item.Evidence.Length == 0 || item.Evidence.Any(e => !corpus.Any(c => Matches(c, e)))))
            throw new InvalidDataException($"{label}/{item.Id}: evidence annotation does not match the corpus.");
        var context = JsonSerializer.SerializeToElement(OllamaClient.BuildContextPayload(retrieved));
        if (referenceCases is not null)
        {
            if (!referenceCases.TryGetValue(item.Id, out var reference))
                throw new InvalidDataException($"No reference case for {item.Id}.");
            var referenceContext = JsonSerializer.Serialize(reference.GetProperty("sentContext"));
            if (referenceContext != JsonSerializer.Serialize(context))
                throw new InvalidDataException($"{item.Id}: sent evidence differs from reference; comparison aborted.");
        }
        var sentIds = context.EnumerateArray().Select(c => c.GetProperty("chunk_id").GetString()!).ToHashSet();
        var row = new CaseResult(item.Id, label, item.Question, item.Answerable, effectiveMode, ms,
            item.Answerable ? RetrievalMetrics.Calculate(retrieved.Select(c => c.Chunk.ChunkKey), relevantIds, 5) : null,
            relevantIds, retrieved.Select(c => c.Chunk.ChunkKey).ToArray(),
            item.Evidence.Length == 0 ? null : item.Evidence.Count(e => context.EnumerateArray().Any(x =>
                corpus.Any(c => c.ChunkKey == x.GetProperty("chunk_id").GetString() && c.FileName == e.File &&
                    (e.HeadingContains is null || c.HeadingPath.Contains(e.HeadingContains, StringComparison.OrdinalIgnoreCase))) &&
                x.GetProperty("text").GetString()!.Contains(e.Contains, StringComparison.OrdinalIgnoreCase))) / (double)item.Evidence.Length,
            route.DirectReply);
        row.EvidenceCoveragePassed = EvidenceCoverage.Covers(route.EffectiveQuery, retrieved);
        row.Category = item.Category;
        row.SentContext = context.Clone();
        if (args.Contains("--generate") && (route.DirectReply is null || args.Contains("--force-llm")) && retrieved.Count > 0)
        {
            watch.Restart();
            try
            {
                if (useNvidia)
                {
                    var waitMs = 2000 - (generationClock.ElapsedMilliseconds - lastCloudRequestMs);
                    if (waitMs > 0) await Task.Delay((int)waitMs);
                    lastCloudRequestMs = generationClock.ElapsedMilliseconds;
                }
                // Exclude deliberate quota pacing from inference latency. No fallback in model evaluation.
                watch.Restart();
                ILlmGenerator generator = useNvidia ? nvidiaGenerator : new OllamaClient(http, experimentConfig);
                var generated = await generator.GenerateGroundedAsync(item.Question, retrieved, null, default);
                row.Answer = generated.Answer;
                row.Supported = generated.Supported;
                row.CitedChunkIds = generated.CitedChunkIds;
                row.CitationValid = generated.Supported && generated.CitedChunkIds.Length > 0 && generated.CitedChunkIds.All(sentIds.Contains);
                row.GuardAccepted = generated.Supported && AnswerVerifier.Verify(generated.Answer, generated.CitedChunkIds, retrieved, item.Question).IsValid;
                row.ReferenceSubstringHit = generated.Supported && item.Expected is not null && generated.Answer.Contains(item.Expected, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or NotSupportedException)
            {
                row.Error = ex.GetType().Name;
                row.HttpStatus = ex is HttpRequestException httpError ? (int?)httpError.StatusCode : null;
            }
            row.GenerationMs = watch.Elapsed.TotalMilliseconds;
        }
        rows.Add(row);
        Console.WriteLine($"{label} {item.Id} R@5={row.Retrieval?.Recall:F2} context={row.ContextEvidenceCoverage:F2} {ms:F0}ms");
        await File.WriteAllTextAsync(Path.Combine(output, "cases.json"), JsonSerializer.Serialize(rows, jsonOptions));
    }
}
var summary = rows.GroupBy(r => r.Configuration).Select(group =>
{
    var answerable = group.Where(r => r.Answerable).ToArray();
    var negative = group.Where(r => !r.Answerable).ToArray();
    var latencies = group.Select(r => r.RetrievalMs).Order().ToArray();
    return new
    {
        configuration = group.Key, count = group.Count(), answerable = answerable.Length, noAnswerCases = negative.Length,
        recallAt5 = answerable.Length == 0 ? (double?)null : answerable.Average(r => r.Retrieval!.Recall), precisionAt5 = answerable.Length == 0 ? (double?)null : answerable.Average(r => r.Retrieval!.Precision),
        mrrAt5 = answerable.Length == 0 ? (double?)null : answerable.Average(r => r.Retrieval!.ReciprocalRank), ndcgAt5 = answerable.Length == 0 ? (double?)null : answerable.Average(r => r.Retrieval!.Ndcg),
        hitAt5 = answerable.Length == 0 ? (double?)null : answerable.Count(r => r.Retrieval!.Hit) / (double)answerable.Length,
        contextEvidenceCoverage = answerable.Length == 0 ? (double?)null : answerable.Average(r => r.ContextEvidenceCoverage!.Value),
        rawRetrievalFalsePositiveRate = negative.Length == 0 ? (double?)null : negative.Count(r => r.RetrievedIds.Length > 0) / (double)negative.Length,
        routerBlockedNegativeRate = negative.Length == 0 ? (double?)null : negative.Count(r => r.RouterReply is not null) / (double)negative.Length,
        evidenceCoverageRejected = group.Count(r => !r.EvidenceCoveragePassed),
        generationAttempted = group.Count(r => r.GenerationMs.HasValue),
        generationErrors = group.Count(r => r.Error is not null),
        generationMeanMs = group.Where(r => r.GenerationMs.HasValue).Select(r => r.GenerationMs).DefaultIfEmpty(null).Average(),
        citationValidCount = group.Count(r => r.CitationValid == true),
        guardAcceptedCount = group.Count(r => r.GuardAccepted == true),
        noAnswerFalseSupportCount = negative.Count(r => r.Supported == true),
        retrievalMedianMs = latencies[latencies.Length / 2], retrievalP95Ms = latencies[(int)Math.Ceiling(latencies.Length * .95) - 1]
    };
}).ToArray();
await File.WriteAllTextAsync(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(new
{
    datasetSha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(datasetPath))),
    embeddingModel = embedding.ModelName, generationProvider = provider, generationModel = useNvidia ? config["Nvidia:Model"] ?? NvidiaLlmClient.DefaultModel : config["Ollama:Model"], outputTokenCap = useNvidia ? config.GetValue("Nvidia:MaxOutputTokens", 512) : 150, nvidiaExtractiveAnswers = useNvidia && config.GetValue("Nvidia:ExtractiveAnswers", false), nvidiaThinking = useNvidia && config.GetValue("Nvidia:EnableThinking", false), nvidiaReasoningBudget = useNvidia ? config.GetValue("Nvidia:ReasoningBudget", 512) : (int?)null, gpuLayers = config.GetValue("Ollama:GpuLayers", 0), generated = args.Contains("--generate"), forceLlm = args.Contains("--force-llm"), referenceContextMatched = referenceCases is not null,
    repeats = 1, queryEmbeddingCache = "prewarmed for every configuration", queryWarmupMs = queryWarmup.Elapsed.TotalMilliseconds, topK = 5, generationTopK = 4, candidatePool = 15, chunkTokensEstimate = 320, corpora, summary,
    limitations = "Binary passage relevance is resolved from manually maintained file/text/heading annotations. Labels need review when corpus changes. Automated guard and substring matches are NOT faithfulness or correctness scores. No FAQ/router shortcut with --force-llm. Provider-specific production prompts/output limits differ; no inference fallback. NVIDIA pacing is excluded from latency. First request may include cold-start cost. No statistical significance from one run."
}, jsonOptions));
string Csv(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
await File.WriteAllLinesAsync(Path.Combine(output, "human-review.csv"),
    new[] { "configuration,id,question,answer,correctness_0_1,faithfulness_0_1,relevance_0_1,notes" }.Concat(
        rows.Select(r => string.Join(",", Csv(r.Configuration), Csv(r.Id), Csv(r.Question), Csv(r.Answer ?? r.RouterReply), "", "", "", ""))), Encoding.UTF8);
Console.WriteLine(JsonSerializer.Serialize(summary, jsonOptions));
Console.WriteLine("DONE " + output);

static bool Matches(KnowledgeChunk chunk, Evidence evidence) => chunk.FileName == evidence.File
    && chunk.Content.Contains(evidence.Contains, StringComparison.OrdinalIgnoreCase)
    && (evidence.HeadingContains is null || chunk.HeadingPath.Contains(evidence.HeadingContains, StringComparison.OrdinalIgnoreCase));
record Evidence(string File, string Contains, string? HeadingContains);
record GoldenCase(string Id, string Question, string? Expected, string Category, bool Answerable, Evidence[] Evidence);
record CaseResult(string Id, string Configuration, string Question, bool Answerable, string Mode, double RetrievalMs,
    RetrievalScores? Retrieval, string[] RelevantIds, string[] RetrievedIds, double? ContextEvidenceCoverage, string? RouterReply)
{
    public string[]? CitedChunkIds { get; set; }
    public bool EvidenceCoveragePassed { get; set; }
    public string Category { get; set; } = "";
    public JsonElement SentContext { get; set; }
    public string? Answer { get; set; }
    public bool? Supported { get; set; }
    public bool? CitationValid { get; set; }
    public bool? GuardAccepted { get; set; }
    public bool? ReferenceSubstringHit { get; set; }
    public double? GenerationMs { get; set; }
    public string? Error { get; set; }
    public int? HttpStatus { get; set; }
}
