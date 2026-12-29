using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>一次检索请求的不可变计划与超时控制；准备阶段只收紧范围，不放宽权限。</summary>
public sealed class RetrievalPlan : IDisposable
{
    public required AiKnowledgeRetrievalRequest Request { get; init; }

    public required AiRagOptions Rag { get; init; }

    public required IReadOnlyCollection<long> VisibleKnowledgeIds { get; init; }

    public required IReadOnlyDictionary<long, AiKnowledgeRetrievalSetting> RetrievalSettings { get; init; }

    public required IReadOnlyDictionary<long, double> WeightByKnowledge { get; init; }

    public required IReadOnlyCollection<long> KeywordKnowledgeIds { get; init; }

    public required IReadOnlyList<AiKnowledgeRetrievalTarget> Targets { get; init; }

    public IReadOnlyCollection<long>? AllowedDocumentIds { get; init; }

    public required int TopK { get; init; }

    public CancellationTokenSource? TimeoutSource { get; set; }

    public CancellationToken TimeoutToken => TimeoutSource?.Token ?? CancellationToken.None;

    public void Dispose() => TimeoutSource?.Dispose();
}

/// <summary>查询向量化结果：模型快照、按模型分组的查询向量与 MMR 使用的原问题向量。</summary>
public sealed record QueryEmbeddingResult(
    IReadOnlyDictionary<string, AiModelCatalogItem> Models,
    IReadOnlyDictionary<string, IReadOnlyList<ReadOnlyMemory<float>>> EmbeddedByModel,
    IReadOnlyDictionary<string, ReadOnlyMemory<float>> QueryVectors);

/// <summary>
/// 一次检索的跨阶段运行上下文：计划、查询向量、召回结果、追踪出口与超时令牌。
/// 召回完成后的重排/后处理只依赖这五项，不再逐层透传散装参数。
/// </summary>
public sealed record RetrievalRun(
    RetrievalPlan Plan,
    QueryEmbeddingResult Embedding,
    RecallOutcome Recall,
    IRetrievalTraceSink Trace,
    CancellationToken TimeoutToken);

/// <summary>召回结果：每轮尝试追加到 rankings / keywordMatches，并记录调试用原始分。</summary>
/// <param name="KeywordTsim">关键词通道 IDF 相似度（仅由 IAiKeywordScorer 产出），供 rank feature 加性提权。</param>
/// <param name="KeywordIdf">逐块词项 IDF 明细，供 trace 复算展示。</param>
public sealed record RecallOutcome(
    IReadOnlyList<IReadOnlyList<AiVectorMatch>> Rankings,
    List<AiVectorMatch> KeywordMatches,
    Dictionary<long, double> VectorDebugScores,
    Dictionary<long, double> TermDebugScores,
    IReadOnlyDictionary<long, double>? KeywordTsim = null,
    IReadOnlyDictionary<long, IReadOnlyList<AiKeywordTermScore>>? KeywordIdf = null);

/// <summary>关键词通道召回结果：匹配列表 + IDF 打分产物。</summary>
public sealed record AiKeywordRecallResult(
    IReadOnlyList<AiVectorMatch> Matches,
    IReadOnlyDictionary<long, double> KeywordTsim,
    IReadOnlyDictionary<long, IReadOnlyList<AiKeywordTermScore>> KeywordIdf);

/// <summary>融合后的候选与其对应就绪引用行。</summary>
public sealed record CitationCandidate(AiKnowledgeCitationRow Row, double Score);

internal static class RetrievalResultFactory
{
    public static AiKnowledgeRetrievalResult Empty() => new([], []);
}

/// <summary>重排开关与模型解析的唯一口径，融合截断与重排步骤共用。</summary>
internal static class RetrievalRerankPolicy
{
    public static (string? ConfiguredKey, string? RerankKey, string? SkipNote) Resolve(
        AiRagOptions rag, AiAgentKnowledgeConfig config)
    {
        var configured = config.RerankModelKey?.Trim();
        var rerankKey = rag.RerankEnabled ? configured : null;
        var skipNote = !string.IsNullOrEmpty(rerankKey)
            ? null
            : string.IsNullOrEmpty(configured)
                ? "未配置重排模型，按融合顺序截断"
                : "重排总开关已关闭，按融合顺序截断";
        return (configured, rerankKey, skipNote);
    }

    public static int CandidateLimit(int topK, string? rerankKey, AiRagOptions rag)
        => string.IsNullOrEmpty(rerankKey)
            ? topK
            : Math.Clamp(Math.Max(topK, rag.RerankCandidateLimit), 1, rag.MaxRetrievalCandidates);
}
