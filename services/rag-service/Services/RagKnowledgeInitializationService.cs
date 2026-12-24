namespace RentalManagement.Services.Rag.Services;

public sealed class RagKnowledgeInitializationService(
    IServiceProvider services,
    IWebHostEnvironment environment,
    IConfiguration configuration,
    ILogger<RagKnowledgeInitializationService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Allow Kestrel and health endpoints to start before optional Ollama work.
        await Task.Yield();
        try
        {
            using var scope = services.CreateScope();
            var ingestion = scope.ServiceProvider.GetRequiredService<DocumentIngestionService>();
            var knowledgeDir = Path.Combine(AppContext.BaseDirectory, "Knowledge");
            await ingestion.SeedDefaultKnowledgeIfEmptyAsync(knowledgeDir, stoppingToken,
                includeDemoPolicies: configuration.GetValue<bool?>("Rag:SeedDemoPolicies") ?? environment.IsDevelopment());
            var count = await ingestion.BackfillMissingEmbeddingsAsync(stoppingToken);
            logger.LogInformation("RAG knowledge initialization completed; embedded {Count} existing chunks.", count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception error)
        {
            logger.LogError(error, "RAG knowledge initialization failed; retry on the next start.");
        }
    }
}
