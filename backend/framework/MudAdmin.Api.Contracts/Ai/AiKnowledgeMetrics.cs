using System.Diagnostics.Metrics;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 知识检索可观测指标：<see cref="System.Diagnostics.Metrics"/> 无外部依赖，不违反模块边界；
/// 导出走平台既有 OpenTelemetry 管道（平台未接入时指标仅在进程内可读，本轮不引入 exporter）。
/// <para>
/// <b>为什么放在 Contracts 而不是知识模块</b>：指标由两处共同埋点——检索侧（知识模块的
/// <c>AiKnowledgeRetriever</c>）与对话侧（<c>MudAdmin.Ai</c> 的多轮改写 / Multi-Query 扩展）。
/// 框架层不能反向依赖模块，因此把 Meter 与全部 instrument 收敛到契约层，两侧共用同一份定义，
/// 避免出现两个同名 Meter、两套口径。
/// </para>
/// <para>
/// 维度只到 <c>vector:{modelKey}</c> 级，不带 collection / 变体，避免指标维度爆炸（R-07）。
/// </para>
/// </summary>
public static class AiKnowledgeMetrics
{
    public const string MeterName = "MudAdmin.AiKnowledge";

    private static readonly Meter Meter = new(MeterName);

    /// <summary>一次知识检索的总耗时（ms）</summary>
    public static readonly Histogram<double> RetrievalDuration =
        Meter.CreateHistogram<double>("retrieval.duration", "ms", "一次知识检索的总耗时");

    /// <summary>查询向量 embedding 耗时（ms）</summary>
    public static readonly Histogram<double> EmbedDuration =
        Meter.CreateHistogram<double>("retrieval.embed.duration", "ms", "查询向量 embedding 耗时");

    /// <summary>Rerank 重排耗时（ms）</summary>
    public static readonly Histogram<double> RerankDuration =
        Meter.CreateHistogram<double>("retrieval.rerank.duration", "ms", "Rerank 重排耗时");

    /// <summary>最终喂入上下文的 token 数</summary>
    public static readonly Histogram<long> ContextTokens =
        Meter.CreateHistogram<long>("retrieval.context.tokens", "{token}", "最终喂入上下文的 token 数");

    /// <summary>向量通道召回条数</summary>
    public static readonly Counter<long> VectorRecallCount =
        Meter.CreateCounter<long>("retrieval.vector.recall.count", "{chunk}", "向量通道召回条数");

    /// <summary>关键词通道召回条数</summary>
    public static readonly Counter<long> KeywordRecallCount =
        Meter.CreateCounter<long>("retrieval.keyword.recall.count", "{chunk}", "关键词通道召回条数");

    /// <summary>融合后候选条数</summary>
    public static readonly Counter<long> FusedCount =
        Meter.CreateCounter<long>("retrieval.fused.count", "{chunk}", "融合后候选条数");

    /// <summary>Rerank 降级次数</summary>
    public static readonly Counter<long> RerankFallbackCount =
        Meter.CreateCounter<long>("retrieval.rerank.fallback.count", "{time}", "Rerank 降级次数");

    /// <summary>重排输入体积收敛次数（单条截断或总量预算用尽）</summary>
    public static readonly Counter<long> RerankInputTrimmedCount =
        Meter.CreateCounter<long>("retrieval.rerank.input.trimmed.count", "{time}", "重排输入体积收敛次数（单条截断或总量预算用尽）");

    /// <summary>关键词通道降级次数</summary>
    public static readonly Counter<long> KeywordFallbackCount =
        Meter.CreateCounter<long>("retrieval.keyword.fallback.count", "{time}", "关键词通道降级次数");

    /// <summary>空结果降级重试后重新命中的次数</summary>
    public static readonly Counter<long> EmptyRetryRecoveredCount =
        Meter.CreateCounter<long>("retrieval.empty.retry.recovered.count", "{time}",
            "空结果降级重试后重新命中的次数");

    /// <summary>空结果三级降级中纯向量兜底轮的执行次数</summary>
    public static readonly Counter<long> EmptyRetryVectorFallbackCount =
        Meter.CreateCounter<long>("retrieval.empty.retry.vector.count", "{time}",
            "空结果三级降级中纯向量兜底轮的执行次数");

    /// <summary>余弦去重丢弃条数</summary>
    public static readonly Counter<long> RedundancyDroppedCount =
        Meter.CreateCounter<long>("retrieval.redundancy.dropped.count", "{chunk}", "余弦去重丢弃条数");

    /// <summary>上下文 token 预算丢弃条数</summary>
    public static readonly Counter<long> BudgetDroppedCount =
        Meter.CreateCounter<long>("retrieval.budget.dropped.count", "{chunk}", "上下文 token 预算丢弃条数");

    /// <summary>多 Embedding 模型导致 MMR 跳过次数</summary>
    public static readonly Counter<long> MmrSkippedCount =
        Meter.CreateCounter<long>("retrieval.mmr.skipped.count", "{time}", "多 Embedding 模型导致 MMR 跳过次数");

    /// <summary>检索服务不可用（503）次数</summary>
    public static readonly Counter<long> RetrievalUnavailableCount =
        Meter.CreateCounter<long>("retrieval.unavailable.count", "{time}", "检索服务不可用（503）次数");

    /// <summary>多轮查询改写成功次数</summary>
    public static readonly Counter<long> QueryCondensedCount =
        Meter.CreateCounter<long>("query.condense.count", "{time}", "多轮查询改写成功次数");

    /// <summary>知识库作用域引用越界丢弃条数（越界引用永不进入响应体）</summary>
    public static readonly Counter<long> ScopeViolationCount =
        Meter.CreateCounter<long>("retrieval.scope.violation.count", "{citation}", "知识库作用域引用越界丢弃条数");

    /// <summary>多轮查询改写降级/跳过次数</summary>
    public static readonly Counter<long> QueryCondenseFallbackCount =
        Meter.CreateCounter<long>("query.condense.fallback.count", "{time}", "多轮查询改写降级/跳过次数");

    /// <summary>Multi-Query 扩展成功次数</summary>
    public static readonly Counter<long> QueryExpandedCount =
        Meter.CreateCounter<long>("query.expand.count", "{time}", "Multi-Query 扩展成功次数");

    /// <summary>Multi-Query 扩展降级/跳过次数</summary>
    public static readonly Counter<long> QueryExpandFallbackCount =
        Meter.CreateCounter<long>("query.expand.fallback.count", "{time}", "Multi-Query 扩展降级/跳过次数");
}
