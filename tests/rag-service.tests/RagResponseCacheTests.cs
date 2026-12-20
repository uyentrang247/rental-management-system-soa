using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class RagResponseCacheTests
{
    private static CachedRagAnswer SampleAnswer(string answer = "Cổng đóng lúc 23h30.") =>
        new(answer, [], ["Giá điện nước?"], 2.1, "may gio dong cua", "POLICY_QUERY");

    [Fact]
    public void SameScopeAndNormalizedQueryHitsCache()
    {
        var cache = new RagResponseCache();
        var normalized = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese("Mấy giờ đóng cửa?"));

        cache.Set(2, 1, normalized, SampleAnswer());

        var repeated = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese("may gio dong cua"));
        Assert.True(cache.TryGet(2, 1, repeated, out var hit));
        Assert.NotNull(hit);
        Assert.Equal("Cổng đóng lúc 23h30.", hit!.Answer);
    }

    [Fact]
    public void DifferentLandlordOrBranchNeverSharesCache()
    {
        var cache = new RagResponseCache();
        cache.Set(2, 1, "gia dien nuoc", SampleAnswer("Điện 3.500 VNĐ/kWh."));

        Assert.False(cache.TryGet(3, 1, "gia dien nuoc", out _));
        Assert.False(cache.TryGet(2, 2, "gia dien nuoc", out _));
        Assert.False(cache.TryGet(null, null, "gia dien nuoc", out _));
        Assert.True(cache.TryGet(2, 1, "gia dien nuoc", out var ownHit));
        Assert.Equal("Điện 3.500 VNĐ/kWh.", ownHit!.Answer);
    }

    [Fact]
    public void InvalidateLandlordAndGlobalClearsAffectedEntries()
    {
        var cache = new RagResponseCache();
        cache.Set(2, 1, "gio dong cua", SampleAnswer("23h30"));
        cache.Set(3, 4, "gio dong cua", SampleAnswer("24h00"));

        cache.Invalidate(2);
        Assert.False(cache.TryGet(2, 1, "gio dong cua", out _));
        Assert.True(cache.TryGet(3, 4, "gio dong cua", out _));

        cache.Invalidate(0);
        Assert.False(cache.TryGet(3, 4, "gio dong cua", out _));
    }
}
