namespace RentalManagement.Services.Rag.Evaluation;

/// <summary>Binary relevance metrics over distinct passage IDs, not answer substring hit rate.</summary>
public record RetrievalScores(double Recall, double Precision, double ReciprocalRank, double Ndcg, bool Hit);

public static class RetrievalMetrics
{
    public static RetrievalScores Calculate(IEnumerable<string> rankedIds, IEnumerable<string> relevantIds, int k)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(k);
        var relevant = relevantIds.ToHashSet(StringComparer.Ordinal);
        if (relevant.Count == 0)
            throw new ArgumentException("Answerable cases require annotated relevant passages.", nameof(relevantIds));
        var ranked = rankedIds.Distinct(StringComparer.Ordinal).Take(k).ToArray();
        var ranks = ranked.Select((id, i) => (id, rank: i + 1)).Where(x => relevant.Contains(x.id)).Select(x => x.rank).ToArray();
        var dcg = ranks.Sum(rank => 1.0 / Math.Log2(rank + 1));
        var ideal = Enumerable.Range(1, Math.Min(k, relevant.Count)).Sum(rank => 1.0 / Math.Log2(rank + 1));
        return new((double)ranks.Length / relevant.Count, (double)ranks.Length / k,
            ranks.Length == 0 ? 0 : 1.0 / ranks[0], dcg / ideal, ranks.Length > 0);
    }
}
