using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai.Memory;

/// <summary>
/// 记忆召回（docs/PRD/AI能力完善方案.md FR-1 + PRD-23 §3.4）：
/// 按"用户 + 智能体（含全局记忆）"加载活跃记忆，用默认 Embedding 模型算查询向量后打分排序取 TopN。
/// <para>
/// <b>单通道</b>（默认，<c>Ai:Memory:VectorEnabled=false</c> 或未装配外部向量后端）：
/// 余弦相似度（无 Embedding 时退化为关键词匹配）× 0.7 + 重要度归一 × 0.3，行为与改造前一致。
/// </para>
/// <para>
/// <b>双通道</b>：关系库通道与外部向量集合（单集合 <c>{CollectionPrefix}_memory</c>，payload 过滤本人/本智能体）
/// 并行召回，按名次 RRF（k=60，复用知识库融合口径）融合并归一化到 0..1；
/// 向量通道异常/超时一律静默降级回单通道——记忆是旁路增强，不能击穿主回答。
/// </para>
/// <para>
/// 排序分在相关性之上叠加小权重热度项 <c>+0.05·ln(1+HitCount)</c>（封顶 0.1，总分再截断到 ≤1），
/// 避免高频记忆把 <c>MinScore</c> 的语义顶穿。命中后异步累加 HitCount/LastHitTime，失败只丢热度不影响本次结果。
/// 独立超时由 <see cref="AiMemoryOptions.RecallTimeoutMs"/> 控制；任何失败都返回空集合。
/// </para>
/// </summary>
public sealed partial class AiAgentMemoryRetriever(
    IAiAgentMemoryStore store,
    IAiMemoryEmbeddingProvider embeddingProvider,
    IOptionsMonitor<AiOptions> options,
    TimeProvider timeProvider,
    ILogger<AiAgentMemoryRetriever> logger,
    IAiMemoryVectorStore? vectorStore = null) : IAiAgentMemoryRetriever
{
    private const double SimilarityWeight = 0.7;
    private const double ImportanceWeight = 0.3;

    /// <summary>RRF 平滑常数：与知识库融合口径（k=60）保持一致</summary>
    private const int RrfK = 60;

    /// <summary>向量通道单轮候选上限（与召回 TopN 不同量级：融合后再裁剪）</summary>
    private const int VectorCandidateLimit = 50;

    /// <summary>热度项系数与封顶：保证总分上界 0.7 + 0.3 + 0.1 且经截断后不超过 1</summary>
    private const double HeatCoefficient = 0.05;
    private const double HeatCap = 0.1;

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
            var vectorMatches = await SearchVectorChannelAsync(settings, request, queryVector, memories, timeout.Token);

            // 相关度只算一次：单通道直接加权；双通道用其名次参与 RRF。
            var similarities = new List<(SysAiAgentMemory Memory, double Similarity)>(memories.Count);
            foreach (var memory in memories)
            {
                var similarity = queryVector is null
                    ? KeywordSimilarity(memory, query)
                    : CosineSimilarity(memory.Embedding, queryVector);
                similarities.Add((memory, similarity));
            }

            var scored = vectorMatches is { Count: > 0 }
                ? ScoreWithFusion(memories, similarities, vectorMatches)
                : ScoreSingleChannel(similarities);

            var recalls = scored
                .Where(item => item.Score >= request.MinScore)
                .OrderByDescending(item => item.Score)
                .ThenByDescending(item => item.Memory.Importance)
                .Take(Math.Max(1, request.TopN))
                .Select(item => new AiMemoryRecall(item.Memory.Id, item.Memory.MemoryType, item.Memory.Content,
                    item.Score))
                .ToList();
            if (recalls.Count > 0)
            {
                RecordHits(store, request.UserId, recalls.Select(item => item.Id).ToList(), now);
            }

            return recalls;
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

    /// <summary>
    /// 向量通道：开关关闭、未装配后端或无查询向量时返回 null（走单通道）；
    /// 检索异常返回 null 而不是空集合，使调用方明确知道"这一路不可用"而非"这一路没命中"。
    /// </summary>
    private async Task<IReadOnlyList<AiMemoryVectorMatch>?> SearchVectorChannelAsync(AiMemoryOptions settings,
        AiMemoryRecallRequest request, IReadOnlyList<float>? queryVector,
        IReadOnlyList<SysAiAgentMemory> memories, CancellationToken ct)
    {
        if (!settings.VectorEnabled || vectorStore is null || queryVector is null || queryVector.Count == 0)
        {
            return null;
        }

        try
        {
            var matches = await vectorStore.SearchAsync(queryVector.ToArray(),
                Math.Clamp(VectorCandidateLimit, 1, 100),
                new AiMemoryVectorFilter(request.UserId, request.AgentId), ct);
            return matches.Where(match => memories.Any(memory => memory.Id == match.MemoryId)).ToList();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 静默降级：关系库通道已能覆盖召回，向量落后只损失一路证据。
            Log.LogVectorChannelFailed(logger, ex);
            return null;
        }
    }

    /// <summary>单通道打分：与改造前逐字一致的口径（余弦/关键词 × 0.7 + 重要度归一 × 0.3）。</summary>
    private static List<(SysAiAgentMemory Memory, double Score)> ScoreSingleChannel(
        List<(SysAiAgentMemory Memory, double Similarity)> similarities)
    {
        var scored = new List<(SysAiAgentMemory Memory, double Score)>(similarities.Count);
        foreach (var (memory, similarity) in similarities)
        {
            scored.Add((memory, Combine(similarity, memory)));
        }

        return scored;
    }

    /// <summary>
    /// 双通道打分：两路各出命中排行，按 RRF(k=60) 求和后按「实际参与通道数」归一化回 0..1，
    /// 再叠加重要度与热度。某一路零命中时只以另一路名次计分（分母同步收缩），
    /// 不得把这一路已有的命中整体清零——向量零命中时必须降级为纯关系库召回（PRD-23 §3.4）。
    /// </summary>
    private static List<(SysAiAgentMemory Memory, double Score)> ScoreWithFusion(
        IReadOnlyList<SysAiAgentMemory> memories,
        IReadOnlyList<(SysAiAgentMemory Memory, double Similarity)> similarities,
        IReadOnlyList<AiMemoryVectorMatch> vectorMatches)
    {
        var byId = memories.ToDictionary(memory => memory.Id);
        var relationRank = similarities
            .Where(item => item.Similarity > 0)
            .OrderByDescending(item => item.Similarity)
            .Select((item, index) => (item.Memory.Id, Rank: index + 1))
            .ToList();

        var vectorRank = vectorMatches
            .OrderByDescending(match => match.Score)
            .Select((match, index) => (match.MemoryId, Rank: index + 1))
            .ToList();
        if (relationRank.Count == 0 && vectorRank.Count == 0)
        {
            return [];
        }

        // 只有一路有命中时分母按该路收缩：否则单通道最高分被腰斩，MinScore 阈值失真。
        var channels = (relationRank.Count > 0 ? 1 : 0) + (vectorRank.Count > 0 ? 1 : 0);

        var relationScore = relationRank.ToDictionary(item => item.Id, item => 1d / (RrfK + item.Rank));
        var vectorScore = vectorRank.ToDictionary(item => item.MemoryId, item => 1d / (RrfK + item.Rank));

        // 归一化：把"各通道名次的倒数和"除以理论满值（每通道第 1 名 × 参与通道数），使融合分回落到 0..1 量纲，
        // 从而沿用同一套权重与 MinScore 阈值口径（PRD-23 §8.3：禁止热度把阈值顶穿）。
        var maxPerChannel = 1d / (RrfK + 1);
        var scored = new List<(SysAiAgentMemory Memory, double Score)>(relationScore.Count);
        foreach (var id in relationScore.Keys.Union(vectorScore.Keys))
        {
            if (!byId.TryGetValue(id, out var memory))
            {
                continue;
            }

            var fused = (relationScore.GetValueOrDefault(id) + vectorScore.GetValueOrDefault(id))
                        / (maxPerChannel * channels);
            scored.Add((memory, Combine(Math.Clamp(fused, 0d, 1d), memory)));
        }

        return scored;
    }

    /// <summary>相关性 × 0.7 + 重要度归一 × 0.3 + 封顶热度，总分截断到 ≤1（MinScore 语义不被漂移）。</summary>
    private static double Combine(double similarity, SysAiAgentMemory memory)
    {
        var heat = Math.Min(HeatCoefficient * Math.Log(1 + Math.Max(0, memory.HitCount)), HeatCap);
        return Math.Min(1d, similarity * SimilarityWeight
                          + memory.Importance / (double)SysAiAgentMemory.MaxImportance * ImportanceWeight
                          + heat);
    }

    /// <summary>
    /// 异步落库命中热度：旁路执行，异常只记 Debug（生产日志噪音考虑）不影响本次召回结果。
    /// internal 便于测试等待与替换。
    /// </summary>
    internal void RecordHits(IAiAgentMemoryStore target, long userId, IReadOnlyList<long> ids, DateTime nowUtc)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await target.RecordHitsAsync(userId, ids, nowUtc, CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogRecordHitsFailed(logger, ex);
            }
        });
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

        [LoggerMessage(Level = LogLevel.Debug, Message = "记忆向量通道不可用，本轮降级为关系库单通道召回")]
        public static partial void LogVectorChannelFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "记忆命中热度累加失败（不影响本次召回）")]
        public static partial void LogRecordHitsFailed(ILogger logger, Exception exception);
    }
}
