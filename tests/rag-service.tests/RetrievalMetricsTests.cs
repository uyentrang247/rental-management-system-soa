using RentalManagement.Services.Rag.Evaluation;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class RetrievalMetricsTests
{
    [Fact]
    public void LectureExampleFindsThreeOfFourRelevantPassagesInTopFive()
    {
        var m = RetrievalMetrics.Calculate(["a", "noise", "b", "c", "other"], ["a", "b", "c", "d"], 5);
        Assert.Equal(.75, m.Recall);
        Assert.Equal(.60, m.Precision);
        Assert.Equal(1, m.ReciprocalRank);
        Assert.InRange(m.Ndcg, 0, 1);
    }

    [Fact]
    public void HitDoesNotMeanCompleteRecallAndDuplicatesDoNotAddRelevance()
    {
        var m = RetrievalMetrics.Calculate(["noise", "a", "a"], ["a", "b"], 3);
        Assert.True(m.Hit);
        Assert.Equal(.5, m.Recall);
        Assert.Equal(1.0 / 3, m.Precision);
        Assert.Equal(.5, m.ReciprocalRank);
        Assert.Equal((1 / Math.Log2(3)) / (1 + 1 / Math.Log2(3)), m.Ndcg, 10);
    }

    [Fact]
    public void MissingEvidenceHasZeroScores()
    {
        Assert.Equal(new RetrievalScores(0, 0, 0, 0, false), RetrievalMetrics.Calculate([], ["a"], 5));
        Assert.Throws<ArgumentException>(() => RetrievalMetrics.Calculate(["a"], [], 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => RetrievalMetrics.Calculate(["a"], ["a"], 0));
    }
}
