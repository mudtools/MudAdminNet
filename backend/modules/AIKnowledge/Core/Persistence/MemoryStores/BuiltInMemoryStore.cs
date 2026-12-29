using System.Collections.Concurrent;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.MemoryStores;

/// <summary>内置进程内记忆向量：零依赖兜底，语义与其余后端一致（余弦）。</summary>
internal sealed class BuiltInMemoryStore : IAiMemoryVectorStore
{
    private readonly ConcurrentDictionary<string, AiMemoryVectorRecord> _points = new(StringComparer.Ordinal);

    public string Provider => AiVectorStoreOptions.BuiltIn;

    public Task EnsureCollectionAsync(int dimension, CancellationToken ct = default)
    {
        if (dimension <= 0)
        {
            throw new InvalidOperationException("记忆向量维度无效");
        }

        return Task.CompletedTask;
    }

    public Task UpsertAsync(IReadOnlyList<AiMemoryVectorRecord> records, CancellationToken ct = default)
    {
        foreach (var record in records)
        {
            _points[record.PointId] = record;
        }

        return Task.CompletedTask;
    }

    public Task DeleteAsync(IReadOnlyList<string> pointIds, CancellationToken ct = default)
    {
        foreach (var pointId in pointIds)
        {
            _points.TryRemove(pointId, out _);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AiMemoryVectorMatch>> SearchAsync(ReadOnlyMemory<float> query, int topK,
        AiMemoryVectorFilter filter, CancellationToken ct = default)
    {
        var results = _points.Values
            .Where(record => record.UserId == filter.UserId
                             && (record.AgentId == null || filter.AgentId != null && record.AgentId == filter.AgentId))
            .Select(record => new AiMemoryVectorMatch(record.MemoryId, Cosine(record.Vector.Span, query.Span)))
            .OrderByDescending(match => match.Score)
            .Take(Math.Clamp(topK, 1, 100))
            .ToList();
        return Task.FromResult<IReadOnlyList<AiMemoryVectorMatch>>(results);
    }

    private static double Cosine(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        if (left.Length != right.Length || left.Length == 0)
        {
            return 0;
        }

        double dot = 0;
        double leftNorm = 0;
        double rightNorm = 0;
        for (var i = 0; i < left.Length; i++)
        {
            dot += left[i] * right[i];
            leftNorm += left[i] * left[i];
            rightNorm += right[i] * right[i];
        }

        return leftNorm <= 0 || rightNorm <= 0 ? 0 : dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm));
    }
}
