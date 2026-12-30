using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Api.Contracts.AI;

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

    /// <summary>关键词通道进入检索的次数（标签 channel：fulltext/like/zero_term，用于计算回退触发率）</summary>
    public static readonly Counter<long> KeywordSearchCount =
        Meter.CreateCounter<long>("retrieval.keyword.search.count", "{query}", "关键词通道检索次数（按通道打标）");

    /// <summary>全文索引回退 LIKE 粗筛次数（标签 reason：zero_hit/exception/timeout）</summary>
    public static readonly Counter<long> KeywordLikeFallbackCount =
        Meter.CreateCounter<long>("retrieval.keyword.like_fallback.count", "{time}",
            "关键词全文索引回退 LIKE 粗筛次数（按原因打标）");

    private static long _keywordSearchCount;
    private static long _keywordLikeFallbackCount;

    /// <summary>进程内累计的关键词通道检索次数（ops/status 回退触发率诊断用，重启清零）。</summary>
    public static long KeywordSearchCountValue => Volatile.Read(ref _keywordSearchCount);

    /// <summary>进程内累计的 LIKE 回退次数（ops/status 回退触发率诊断用，重启清零）。</summary>
    public static long KeywordLikeFallbackCountValue => Volatile.Read(ref _keywordLikeFallbackCount);

    /// <summary>记录一次关键词通道检索（channel：fulltext/like/zero_term）</summary>
    public static void OnKeywordSearch(string channel)
    {
        Interlocked.Increment(ref _keywordSearchCount);
        KeywordSearchCount.Add(1, new KeyValuePair<string, object?>("channel", channel));
    }

    /// <summary>记录一次全文索引回退 LIKE（reason：zero_hit/exception/timeout）</summary>
    public static void OnKeywordLikeFallback(string reason)
    {
        Interlocked.Increment(ref _keywordLikeFallbackCount);
        KeywordLikeFallbackCount.Add(1, new KeyValuePair<string, object?>("reason", reason));
    }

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

    /// <summary>索引期 token 计数降级次数（tokenizer_mode：fallback=启发式、asset_missing=词表资产缺失；real/asset 为正常口径）</summary>
    public static readonly Counter<long> TokenizerFallbackCount =
        Meter.CreateCounter<long>("indexing.tokenizer.fallback.count", "{time}",
            "索引期 token 计数降级次数（按档位打标）");

    /// <summary>超窗嵌入输入按比例阶梯裁剪重发次数</summary>
    public static readonly Counter<long> EmbeddingWindowShrinkCount =
        Meter.CreateCounter<long>("indexing.embedding.window.shrink.count", "{time}",
            "超窗嵌入输入按比例阶梯裁剪重发次数");

    /// <summary>
    /// 索引期未获得向量而被置空的块数（reason：window_exhausted 逐档裁剪仍失败 / duration_budget 时长预算耗尽 / blocks_budget 块数预算耗尽）
    /// </summary>
    public static readonly Counter<long> EmbeddingDegradedBlocksCount =
        Meter.CreateCounter<long>("indexing.embedding.degraded_blocks.count", "{block}",
            "索引期被置空向量的块数（按原因打标）");

    /// <summary>切块策略回退次数（reason：recursive_reason 缺句向量回落递归 / pipeline_sentence_reason DSL 内同因回落）</summary>
    public static readonly Counter<long> ChunkingFallbackCount =
        Meter.CreateCounter<long>("indexing.chunking.fallback.count", "{time}",
            "切块策略回退次数（按原因打标）");

    private static long _tokenizerFallbackCount;
    private static long _embeddingDegradedBlocks;
    private static long _chunkingFallbackCount;

    /// <summary>进程内累计的 token 计数降级次数（运维诊断用，重启清零）。</summary>
    public static long TokenizerFallbackCountValue => Volatile.Read(ref _tokenizerFallbackCount);

    /// <summary>进程内累计的被置空嵌入块数（运维诊断用，重启清零）。</summary>
    public static long EmbeddingDegradedBlocksValue => Volatile.Read(ref _embeddingDegradedBlocks);

    /// <summary>进程内累计的切块策略回退次数（运维诊断用，重启清零）。</summary>
    public static long ChunkingFallbackCountValue => Volatile.Read(ref _chunkingFallbackCount);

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

    /// <summary>记录一次 token 计数降级（tokenizer_mode：fallback=启发式、asset_missing=词表资产缺失）</summary>
    public static void OnTokenizerFallback(string tokenizerMode)
    {
        Interlocked.Increment(ref _tokenizerFallbackCount);
        TokenizerFallbackCount.Add(1, new KeyValuePair<string, object?>("tokenizer_mode", tokenizerMode));
    }

    /// <summary>记录一次超窗输入按比例裁剪重发</summary>
    public static void OnEmbeddingWindowShrink()
        => EmbeddingWindowShrinkCount.Add(1);

    /// <summary>记录若干块未获得向量而被置空（reason：window_exhausted/duration_budget/blocks_budget）。</summary>
    public static void OnEmbeddingDegradedBlocks(int blocks, string reason)
    {
        if (blocks <= 0)
        {
            return;
        }

        Interlocked.Add(ref _embeddingDegradedBlocks, blocks);
        EmbeddingDegradedBlocksCount.Add(blocks, new KeyValuePair<string, object?>("reason", reason));
    }

    /// <summary>记录一次切块策略回退（reason：recursive_reason/pipeline_sentence_reason）。</summary>
    public static void OnChunkingFallback(string reason)
    {
        Interlocked.Increment(ref _chunkingFallbackCount);
        ChunkingFallbackCount.Add(1, new KeyValuePair<string, object?>("reason", reason));
    }

    /// <summary>
    /// 召回期零长度语义占位块剔除条数（reason：filter_empty 入口剔除 / share_cap 占比护栏）
    /// </summary>
    public static readonly Counter<long> PlaceholderFilteredCount =
        Meter.CreateCounter<long>("retrieval.placeholder.filtered.count", "{chunk}",
            "召回期零长度语义占位块剔除条数（按原因打标）");

    /// <summary>记录一条占位块剔除（reason：filter_empty/share_cap）</summary>
    public static void OnPlaceholderFiltered(string reason)
        => PlaceholderFilteredCount.Add(1, new KeyValuePair<string, object?>("reason", reason));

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

    /// <summary>记录一次知识编译耗时与结果（指标定义见 <see cref="AiRagMetrics"/>）</summary>
    public static void OnCompile(double elapsedMs, string result)
        => AiRagMetrics.OnCompile(elapsedMs, result);

    /// <summary>记录一次编译期图谱/本体抽取降级（stage：graph/ontology）</summary>
    public static readonly Counter<long> GraphExtractSkipCount =
        Meter.CreateCounter<long>("rag.graph.extract.skip", "{skip}", "编译期图谱/本体抽取降级次数");

    /// <summary>记录一次结构导航工具调用（指标定义见 <see cref="AiRagMetrics"/>）</summary>
    public static void OnNavigateCall(string tool, string result)
        => AiRagMetrics.OnNavigateCall(tool, result);

    /// <summary>记录一次编译期图谱/本体抽取降级（stage：graph/ontology）</summary>
    public static void OnGraphExtractSkip(string stage)
        => GraphExtractSkipCount.Add(1, new KeyValuePair<string, object?>("stage", stage));

    /// <summary>记录一次图谱/本体工具调用（指标定义见 <see cref="AiRagMetrics"/>）</summary>
    public static void OnGraphExplore(string tool, string result)
        => AiRagMetrics.OnGraphExplore(tool, result);

    /// <summary>
    /// 记录一次判定头结果（指标定义见 <see cref="AiRagMetrics"/>；head：local/remote/off）。
    /// </summary>
    public static void OnJudge(long count, string result, string? reason = null,
        string head = AiDecisionHeadModes.Local)
        => AiRagMetrics.OnJudge(count, result, reason, head);

    private static readonly Counter<long> ClaimsCompileCounter =
        Meter.CreateCounter<long>("ai.rag.claims.compile", "{time}", "Claim 编译阶段结果计数（mode=compiled/skipped/failed）");

    private static readonly Counter<long> ClaimsEvidenceRejectedCounter =
        Meter.CreateCounter<long>("ai.rag.claims.evidence.rejected", "{claim}", "Claim 证据门拒绝/清空引文计数");

    private static readonly Counter<long> ClaimsServedCounter =
        Meter.CreateCounter<long>("ai.rag.claims.served", "{time}", "工具结果呈现 Claim 次数");

    private static readonly Counter<long> JudgeBatchDegradedCounter =
        Meter.CreateCounter<long>("ai.rag.judge.batch_degraded", "{batch}", "判官单批降级保留批次数");

    private static readonly Counter<long> CompileCacheCounter =
        Meter.CreateCounter<long>("ai.rag.compile_cache", "{time}", "编译 LLM 缓存访问结果（result=hit/miss/write）");

    public static void OnClaimsCompile(string mode)
        => ClaimsCompileCounter.Add(1, new KeyValuePair<string, object?>("mode", mode));

    public static void OnClaimsEvidenceRejected(string gate, string reason)
        => ClaimsEvidenceRejectedCounter.Add(1,
            new KeyValuePair<string, object?>("gate", gate),
            new KeyValuePair<string, object?>("reason", reason));

    public static void OnClaimsServed(string tool, string result)
        => ClaimsServedCounter.Add(1,
            new KeyValuePair<string, object?>("tool", tool),
            new KeyValuePair<string, object?>("result", result));

    public static void OnJudgeBatchDegraded(string side, int count)
        => JudgeBatchDegradedCounter.Add(count, new KeyValuePair<string, object?>("side", side));

    public static void OnCompileCache(string kind, string result)
        => CompileCacheCounter.Add(1,
            new KeyValuePair<string, object?>("kind", kind),
            new KeyValuePair<string, object?>("result", result));
}
