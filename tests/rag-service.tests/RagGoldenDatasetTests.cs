using System.Text.Json;
using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class RagGoldenDatasetTests
{
    [Theory]
    [InlineData(ChunkingStrategy.FixedSize)]
    [InlineData(ChunkingStrategy.Recursive)]
    [InlineData(ChunkingStrategy.StructureAware)]
    public async Task EveryEvidenceLabelResolvesAgainstWholeCorpus(ChunkingStrategy strategy)
    {
        using var dataset = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Evaluation", "dataset.json")));
        var cases = dataset.RootElement.EnumerateArray().ToArray();
        Assert.Equal(32, cases.Length);
        Assert.Equal(cases.Length, cases.Select(c => c.GetProperty("id").GetString()).Distinct().Count());
        Assert.Equal(6, cases.Count(c => !c.GetProperty("answerable").GetBoolean()));
        foreach (var item in cases)
        {
            var evidence = item.GetProperty("evidence").EnumerateArray().ToArray();
            Assert.Equal(item.GetProperty("answerable").GetBoolean(), evidence.Length > 0);
            foreach (var label in evidence)
            {
                var file = label.GetProperty("file").GetString()!;
                var content = DocumentExtractor.CleanText(await File.ReadAllTextAsync(
                    Path.Combine(AppContext.BaseDirectory, "Knowledge", file)));
                var chunks = TextChunker.Chunk(content, file, strategy, 320, .15);
                Assert.Contains(chunks, c => c.Content.Contains(label.GetProperty("contains").GetString()!, StringComparison.OrdinalIgnoreCase)
                    && (!label.TryGetProperty("headingContains", out var heading)
                        || c.HeadingPath.Contains(heading.GetString()!, StringComparison.OrdinalIgnoreCase)));
            }
        }
    }
}
