using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai.Memory;

/// <summary>
/// 记忆召回（docs/PRD/AI能力完善方案.md FR-1）：
/// 按"用户 + 智能体（含全局记忆）"加载活跃记忆，用默认 Embedding 模型算查询向量，
/// 进程内余弦后按 <c>相似度 × 0.7 + 重要度/10 × 0.3</c> 排序取 TopN；
/// 无向量（无 Embedding 模型/写入失败）时退化为关键词匹配。
/// <para>
/// 任何失败/超时都返回空集合：记忆是旁路增强，不能击穿主回答。
/// 独立超时由 <see cref="AiMemoryOptions.RecallTimeoutMs"/> 控制。
/// </para>
/// </summary>
public sealed partial class AiAgentMemoryRetriever(
    IAiAgentMemoryStore store,
    IAiMemoryEmbeddingProvider embeddingProvider,
    IOptionsMonitor<AiOptions> options,
    TimeProvider timeProvider,
    ILogger<AiAgentMemoryRetriever> logger) : IAiAgentMemoryRetriever
{
    private const double SimilarityWeight = 0.7;
    private const double ImportanceWeight = 0.3;

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public async Task<IReadOnlyList<AiMemoryRecall>> RecallAsync(AiMemoryRecallRequest request,
        CancellationToken ct = default)
    {
        var settings = options.CurrentValue.Memory;
        if (!settings.Enabled)
        {
            return [];
        }

        var query = request.Query?.Trim() ?? string.Empty;
        // 寒暄与短查询不召回：避免"你好"命中任何记忆
        if (query.Length < 4)
        {
            return [];
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(200, settings.RecallTimeoutMs)));
        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var memories = await store.LoadActiveAsync(request.UserId, request.AgentId,
                Math.Max(1, settings.MaxItemsPerUser), now, timeout.Token);
            if (memories.Count == 0)
            {
                return [];
            }

            var queryVector = await embeddingProvider.TryEmbedQueryAsync(query, timeout.Token);
            var scored = new List<(SysAiAgentMemory Memory, double Score)>();
            foreach (var memory in memories)
            {
                var similarity = queryVector is null
                    ? KeywordSimilarity(memory, query)
                    : CosineSimilarity(memory.Embedding, queryVector);
                var score = similarity * SimilarityWeight
                            + memory.Importance / (double)SysAiAgentMemory.MaxImportance * ImportanceWeight;
                if (score >= request.MinScore)
                {
                    scored.Add((memory, score));
                }
            }

            return scored
                .OrderByDescending(item => item.Score)
                .ThenByDescending(item => item.Memory.Importance)
                .Take(Math.Max(1, request.TopN))
                .Select(item => new AiMemoryRecall(item.Memory.Id, item.Memory.MemoryType, item.Memory.Content,
                    item.Score))
                .ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.LogRecallTimeout(logger, settings.RecallTimeoutMs);
            return [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogRecallFailed(logger, ex);
            return [];
        }
    }

    /// <summary>余弦相似度：向量缺失/维度不一致返回 0。</summary>
    private static double CosineSimilarity(string? embeddingJson, IReadOnlyList<float> queryVector)
    {
        if (string.IsNullOrWhiteSpace(embeddingJson) || queryVector.Count == 0)
        {
            return 0;
        }

        float[]? vector;
        try
        {
            vector = JsonSerializer.Deserialize<float[]>(embeddingJson, JsonOptions);
        }
        catch (JsonException)
        {
            return 0;
        }

        if (vector is null || vector.Length != queryVector.Count)
        {
            return 0;
        }

        double dot = 0;
        double left = 0;
        double right = 0;
        for (var i = 0; i < vector.Length; i++)
        {
            dot += vector[i] * queryVector[i];
            left += vector[i] * vector[i];
            right += queryVector[i] * queryVector[i];
        }

        if (left <= 0 || right <= 0)
        {
            return 0;
        }

        return dot / (Math.Sqrt(left) * Math.Sqrt(right));
    }

    /// <summary>
    /// 关键词退化：正文包含整句记 1；关键词命中记 0.8；否则 0。
    /// 拼音/CJK 不做分词，保证零依赖可运行。
    /// </summary>
    private static double KeywordSimilarity(SysAiAgentMemory memory, string query)
    {
        if (memory.Content.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        var keywords = memory.Keywords?.Split([',', '，', ';', '；', ' ', '\t'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        return keywords.Any(keyword => keyword.Length >= 2
                                       && (query.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                                           || keyword.Contains(query, StringComparison.OrdinalIgnoreCase)))
            ? 0.8
            : 0;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "记忆召回超时（{TimeoutMs}ms），本轮按无记忆继续")]
        public static partial void LogRecallTimeout(ILogger logger, int timeoutMs);

        [LoggerMessage(Level = LogLevel.Warning, Message = "记忆召回失败，本轮按无记忆继续")]
        public static partial void LogRecallFailed(ILogger logger, Exception exception);
    }
}
