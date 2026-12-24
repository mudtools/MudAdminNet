using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 知识检索/索引/向量同步可观测指标：<see cref="System.Diagnostics.Metrics"/> 无外部依赖、不违反模块边界；
/// Meter 名统一取自 <see cref="TelemetryNames"/>，由宿主 <c>AddMudAdminObservability</c> 全量订阅后进入 OpenTelemetry 导出管道。
/// <para>
/// Meter 与全部 instrument 收敛在契约层：检索侧（<c>AiKnowledgeRetriever</c>）与对话侧（多轮改写 / Multi-Query 扩展）共用同一份定义，避免两个同名 Meter、两套口径。
/// </para>
/// <para>
/// 维度只到 <c>vector:{modelKey}</c> 级，不带 collection / 变体，避免指标维度爆炸。
/// </para>
/// </summary>
public static class AiKnowledgeMetrics
{
    public const string MeterName = TelemetryNames.AiKnowledgeMeter;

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

    /// <summary>索引处理耗时（毫秒，标签 result）</summary>
    public static readonly Histogram<double> IndexingDuration =
        Meter.CreateHistogram<double>("indexing.duration", "ms", "知识文档索引处理耗时");

    /// <summary>索引失败次数（标签 reason）</summary>
    public static readonly Counter<long> IndexingFailedCount =
        Meter.CreateCounter<long>("indexing.failed.count", "{time}", "知识文档索引失败次数");

    /// <summary>实际重试执行次数（claim 成功且 Attempts &gt; 1）</summary>
    public static readonly Counter<long> IndexingRetryCount =
        Meter.CreateCounter<long>("indexing.retry.count", "{time}", "知识文档索引实际重试执行次数");

    /// <summary>向量同步单条耗时（毫秒，标签 operation / result）</summary>
    public static readonly Histogram<double> VectorSyncDuration =
        Meter.CreateHistogram<double>("vector_sync.duration", "ms", "外部向量同步单条处理耗时");

    /// <summary>向量同步失败次数（标签 operation / reason）</summary>
    public static readonly Counter<long> VectorSyncFailedCount =
        Meter.CreateCounter<long>("vector_sync.failed.count", "{time}", "外部向量同步失败次数");

    /// <summary>向量同步瞬时重试次数（标签 operation）</summary>
    public static readonly Counter<long> VectorSyncRetryCount =
        Meter.CreateCounter<long>("vector_sync.retry.count", "{time}", "外部向量同步瞬时重试次数");

    /// <summary>向量同步转入死信次数（标签 operation）</summary>
    public static readonly Counter<long> VectorSyncDeadLetterCount =
        Meter.CreateCounter<long>("vector_sync.dead_letter.count", "{time}", "外部向量同步转入死信次数");

    /// <summary>记录一次索引耗时（result：success/reused/failed/transient/canceled/skipped）</summary>
    public static void OnIndexingDuration(double elapsedMs, string result)
        => IndexingDuration.Record(elapsedMs, new KeyValuePair<string, object?>("result", result));

    /// <summary>记录一次索引失败（reason：transient/parse/embedding/vector/enrichment/ocr/attempts_exhausted/unknown）</summary>
    public static void OnIndexingFailed(string reason)
        => IndexingFailedCount.Add(1, new KeyValuePair<string, object?>("reason", reason));

    /// <summary>记录一次实际重试执行</summary>
    public static void OnIndexingRetry()
        => IndexingRetryCount.Add(1);

    /// <summary>记录一条向量同步耗时（operation：upsert/delete；result：success/failed）</summary>
    public static void OnVectorSyncDuration(double elapsedMs, string operation, string result)
        => VectorSyncDuration.Record(elapsedMs,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("result", result));

    /// <summary>记录一条向量同步失败（operation：upsert/delete；reason：transient/permanent/concurrency/unknown）</summary>
    public static void OnVectorSyncFailed(string operation, string reason)
        => VectorSyncFailedCount.Add(1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("reason", reason));

    /// <summary>记录一次向量同步瞬时重试（operation：upsert/delete）</summary>
    public static void OnVectorSyncRetry(string operation)
        => VectorSyncRetryCount.Add(1, new KeyValuePair<string, object?>("operation", operation));

    /// <summary>记录一次向量同步转入死信（operation：delete）</summary>
    public static void OnVectorSyncDeadLetter(string operation)
        => VectorSyncDeadLetterCount.Add(1, new KeyValuePair<string, object?>("operation", operation));

    /// <summary>
    /// Agentic 多步检索轮次（标签 <c>agentId</c> / <c>depth</c>）：标识多步检索强度。
    /// 每完成一次 <c>search_knowledge</c> 计一轮（含零命中轮）；精读/列举不计轮次，与账本口径一致。
    /// </summary>
    public static readonly Counter<long> AgenticRoundCount =
        Meter.CreateCounter<long>("retrieval.agentic.round.count", "{round}",
            "Agentic 多步检索轮次（按智能体/深度档位打标）");

    /// <summary>知识编译单次执行耗时（毫秒，标签 result：compiled/reused/skipped/busy/failed）</summary>
    public static readonly Histogram<double> CompileDuration =
        Meter.CreateHistogram<double>("rag.compile.duration", "ms", "知识编译单次执行耗时");

    /// <summary>知识编译执行结果次数（标签 result：compiled/reused/skipped/busy/failed）</summary>
    public static readonly Counter<long> CompileResultCount =
        Meter.CreateCounter<long>("rag.compile.result", "{time}", "知识编译执行结果次数");

    /// <summary>结构导航工具调用次数（标签 tool：navigate_tree；result：ok/not_compiled/forbidden/blocked/error）</summary>
    public static readonly Counter<long> NavigateCallCount =
        Meter.CreateCounter<long>("rag.navigate.call", "{call}", "结构导航工具调用次数");

    /// <summary>图谱/本体工具调用次数（标签 tool：graph_explore/traverse_ontology；result：ok/not_compiled/forbidden/blocked/error）</summary>
    public static readonly Counter<long> GraphExploreCallCount =
        Meter.CreateCounter<long>("rag.graph.explore", "{call}", "图谱/本体工具调用次数");

    /// <summary>编译期图谱/本体抽取降级次数（标签 stage：graph/ontology）</summary>
    public static readonly Counter<long> GraphExtractSkipCount =
        Meter.CreateCounter<long>("rag.graph.extract.skip", "{skip}", "编译期图谱/本体抽取降级次数");

    /// <summary>
    /// 候选判官结果（标签 result：kept/dropped/degraded；degraded 附 reason）：
    /// kept/dropped 按候选条数计，degraded 按调用次数计。
    /// </summary>
    public static readonly Counter<long> JudgeResultCount =
        Meter.CreateCounter<long>("retrieval.judge", "{result}", "候选相关性判官结果");

    /// <summary>记录一次知识编译耗时与结果</summary>
    public static void OnCompile(double elapsedMs, string result)
    {
        CompileDuration.Record(elapsedMs, new KeyValuePair<string, object?>("result", result));
        CompileResultCount.Add(1, new KeyValuePair<string, object?>("result", result));
    }

    /// <summary>记录一次结构导航工具调用（result：ok/not_compiled/forbidden/blocked/error）</summary>
    public static void OnNavigateCall(string tool, string result)
        => NavigateCallCount.Add(1,
            new KeyValuePair<string, object?>("tool", tool),
            new KeyValuePair<string, object?>("result", result));

    /// <summary>记录一次图谱/本体工具调用（result：ok/not_compiled/forbidden/blocked/error）</summary>
    public static void OnGraphExplore(string tool, string result)
        => GraphExploreCallCount.Add(1,
            new KeyValuePair<string, object?>("tool", tool),
            new KeyValuePair<string, object?>("result", result));

    /// <summary>记录一次编译期图谱/本体抽取降级（stage：graph/ontology）</summary>
    public static void OnGraphExtractSkip(string stage)
        => GraphExtractSkipCount.Add(1, new KeyValuePair<string, object?>("stage", stage));

    /// <summary>记录一次判官调用结果（result：kept/dropped/degraded；degraded 附 reason）</summary>
    public static void OnJudge(long count, string result, string? reason = null)
    {
        if (reason is null)
        {
            JudgeResultCount.Add(count, new KeyValuePair<string, object?>("result", result));
            return;
        }

        JudgeResultCount.Add(count,
            new KeyValuePair<string, object?>("result", result),
            new KeyValuePair<string, object?>("reason", reason));
    }
}
