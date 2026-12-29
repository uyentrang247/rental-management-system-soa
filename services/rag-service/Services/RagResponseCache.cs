using System.Collections.Concurrent;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

public sealed record CachedRagAnswer(
    string Answer,
    SourceCitation[] Citations,
    string[] FollowUpSuggestions,
    double TopScore,
    string EffectiveQuery,
    string Intent);

/// <summary>
/// Thread-safe in-memory response cache for standalone RAG policy queries.
/// Strictly isolated by (LandlordId, BranchId, GlobalVersion, LandlordVersion, NormalizedQuery).
/// Automatically invalidated when a landlord or admin ingests or deletes knowledge documents.
/// </summary>
public sealed class RagResponseCache
{
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(10);
    private const int MaxEntries = 500;

    private readonly ConcurrentDictionary<string, CacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<long, long> _landlordVersions = new();
    private long _globalVersion;

    private sealed record CacheEntry(CachedRagAnswer Value, DateTimeOffset ExpiresAt, long Ticks);

    public bool TryGet(long? landlordId, long? branchId, string normalizedQuery, out CachedRagAnswer? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(normalizedQuery))
            return false;

        var key = BuildKey(landlordId, branchId, normalizedQuery);
        if (!_entries.TryGetValue(key, out var entry))
            return false;

        if (DateTimeOffset.UtcNow >= entry.ExpiresAt)
        {
            _entries.TryRemove(key, out _);
            return false;
        }

        value = entry.Value;
        return true;
    }

    public void Set(long? landlordId, long? branchId, string normalizedQuery, CachedRagAnswer value)
    {
        if (string.IsNullOrWhiteSpace(normalizedQuery))
            return;

        var now = DateTimeOffset.UtcNow;
        var key = BuildKey(landlordId, branchId, normalizedQuery);
        _entries[key] = new CacheEntry(value, now.Add(DefaultTtl), now.UtcTicks);

        if (_entries.Count > MaxEntries)
            TrimEntries(now);
    }

    public void Invalidate(long? landlordId)
    {
        if (landlordId is null or <= 0)
        {
            Interlocked.Increment(ref _globalVersion);
            _entries.Clear();
            return;
        }

        _landlordVersions.AddOrUpdate(landlordId.Value, 1, static (_, current) => current + 1);
        var prefix = $"{landlordId.Value}:";
        foreach (var key in _entries.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
                _entries.TryRemove(key, out _);
        }
    }

    private string BuildKey(long? landlordId, long? branchId, string normalizedQuery)
    {
        var lid = landlordId ?? 0;
        var bid = branchId ?? 0;
        var globalVer = Interlocked.Read(ref _globalVersion);
        var landlordVer = GetLandlordVersion(landlordId);
        return $"{lid}:{bid}:g{globalVer}:l{landlordVer}:{normalizedQuery.Trim()}";
    }

    private long GetLandlordVersion(long? landlordId) =>
        landlordId is > 0 && _landlordVersions.TryGetValue(landlordId.Value, out var version) ? version : 0;

    private void TrimEntries(DateTimeOffset now)
    {
        foreach (var pair in _entries)
        {
            if (now >= pair.Value.ExpiresAt)
                _entries.TryRemove(pair.Key, out _);
        }

        if (_entries.Count <= MaxEntries)
            return;

        var removeCount = _entries.Count - MaxEntries;
        var oldest = _entries.OrderBy(p => p.Value.Ticks).Take(removeCount).Select(p => p.Key).ToList();
        foreach (var key in oldest)
            _entries.TryRemove(key, out _);
    }
}
