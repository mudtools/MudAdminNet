using System.Diagnostics;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 知识检索实现。
/// <para>
/// <b>权限口径</b>：知识库是资源级授权对象。检索前先按当前用户的 <c>read</c> 可见性收紧
/// Agent 绑定的知识库集合，再进入召回；上下文与引用均由同一批可见目标产生，避免
/// "列表不可见但对话可读"的越权。历史会话引用另由 <c>IAiCitationAccessChecker</c> 复核。
/// </para>
/// <para>
/// <b>召回链路</b>：向量召回（多模型/多存储）+ 关键词召回（本地分段 LIKE 粗筛后内存打分）
/// 一并进入融合（默认加权求和，`FusionMode=Rrf` 可回退名次融合）；空结果按「放宽阈值 → 纯向量兜底」三级降级；
/// 库级 rank feature 开启时按「融合分 + 标签相似度 + 块重要度」重排；
/// 智能体配置了 Rerank 模型且总开关开启时，对融合后的候选做重排（送排文本按标题/关键词/问题加权），
/// 未配置、模型不可用或调用失败均降级为融合原顺序；父子模式下命中的子块聚合提升为父块正文喂给模型。
/// </para>
/// </summary>
public sealed partial class AiKnowledgeRetriever(
    IAiKnowledgeRepository repository,
    IAiKnowledgeCatalog knowledgeCatalog,
    IAiModelCatalog modelCatalog,
    IEmbeddingClient embeddingClient,
    IRerankClient rerankClient,
    IAiVectorStoreResolver vectorStoreResolver,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions,
    ILogger<AiKnowledgeRetriever> logger,
    ICurrentUser currentUser,
    IAiKnowledgeQueryExpander? queryExpander = null,
    IEmbeddingCache? embeddingCache = null) : IKnowledgeRetriever, IAiKnowledgePreviewer
{
    /// <summary>降级重试轮的通道名前缀：与首轮通道同名会让 trace 出现两行同名通道，无法区分是哪一轮的命中。</summary>
    private const string RetryChannelPrefix = "degraded_retry:";

    public async Task<AiKnowledgePreviewVo> PreviewAsync(AiKnowledgePreviewBo request,
        CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        // 只有显式要调试信息时才创建采集器，IncludeTrace=false 的响应体与基线逐位一致。
        var trace = request.IncludeTrace ? new RetrievalTraceCollector() : null;
        // 预览配额必须归属真实登录用户（PRD-25 §4.4）：固定传 0 会让重试/审计对不上人，且配额无法正确预扣。
        var userId = currentUser.UserId ?? 0;
        IReadOnlyList<string>? alternativeQueries = null;
        if (request.EnableQueryExpansion && queryExpander is not null)
        {
            alternativeQueries = await ExpandPreviewQueriesAsync(request, queryExpander, userId, ct);
        }

        // 三路相似度只在召回测试（IncludeTrace）下采集，生产对话链路零额外开销。
        var breakdowns = trace is null
            ? null
            : new Dictionary<long, AiKnowledgeSimilarityBreakdown>();
        var result = await RetrieveWithTraceAsync(new AiKnowledgeRetrievalRequest(
            userId,
            0,
            0,
            request.Query,
            request.KnowledgeIds,
            new AiAgentKnowledgeConfig(true, request.TopK, request.Threshold, null, false, null,
                request.RerankModelKey),
            12_000, alternativeQueries, request.MetadataFilter, request.MetadataKeys), trace, breakdowns, ct);
        var citationChunkIds = result.Citations.Select(citation => citation.ChunkId).Distinct().ToArray();
        IReadOnlyList<AiKnowledgeCitationRow> rows = citationChunkIds.Length == 0
            ? []
            : await repository.ListReadyCitationRowsAsync(citationChunkIds, ct);
        var rowMap = rows.ToDictionary(row => row.ChunkId);
        // 高亮区间只在服务端按检索词计算；无原文权限时 snippet 已脱敏，区间基于脱敏文本（PRD-25 §4.6.1）。
        var queryTokens = AiKnowledgeKeywordSearch.Tokenize(request.Query);
        var items = result.Citations
            .Select(citation =>
            {
                rowMap.TryGetValue(citation.ChunkId, out var row);
                return new AiKnowledgePreviewItem(citation.KnowledgeId, citation.KnowledgeName,
                    citation.DocumentId, citation.DocumentCode ?? "", citation.FileName, citation.ChunkId,
                    citation.ChunkNo, citation.Snippet, citation.Score,
                    row?.StartPosition ?? 0, row?.EndPosition ?? 0, row?.Heading, row?.Page,
                    row?.Top, row?.Left,
                    AiSnippetHighlighter.Compute(citation.Snippet, queryTokens),
                    breakdowns?.GetValueOrDefault(citation.ChunkId));
            })
            .ToArray();
        return new AiKnowledgePreviewVo(items, (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
            trace?.Build());
    }

    /// <summary>
    /// 预览端多查询扩展（PRD-25 §4.4）：仅当调用方显式开启且至少一个目标库开启库级开关时才调用端口，
    /// 变体填入既有 <c>AlternativeQueries</c>；没有任何库开启时保持单查询，端口内部失败自行降级为空。
    /// </summary>
    private async Task<IReadOnlyList<string>?> ExpandPreviewQueriesAsync(AiKnowledgePreviewBo request,
        IAiKnowledgeQueryExpander queryExpander, long userId, CancellationToken ct)
    {
        var enabled = (await repository.ListQueryExpansionSettingsAsync(request.KnowledgeIds, ct))
            .Where(static setting => setting.Enabled)
            .ToArray();
        if (enabled.Length == 0)
        {
            return null;
        }
        // 多库混合时取首个显式指定的模型；全部留空则交给端口按默认 Chat 模型解析。
        var modelKey = enabled.Select(static setting => setting.ModelKey)
            .FirstOrDefault(static key => !string.IsNullOrWhiteSpace(key));
        return await queryExpander.ExpandAsync(request.Query, modelKey, userId, 0, ct);
    }

    public Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        CancellationToken ct = default)
        => RetrieveWithTraceAsync(request, null, null, ct);

    /// 带链路调试采集的检索入口，仅供预览使用；<paramref name="trace"/> 为 null 时与对外入口等价。</summary>
    internal async Task<AiKnowledgeRetrievalResult> RetrieveWithTraceAsync(AiKnowledgeRetrievalRequest request,
        RetrievalTraceCollector? trace, Dictionary<long, AiKnowledgeSimilarityBreakdown>? breakdowns,
        CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            return await RetrieveCoreAsync(request, trace, breakdowns, ct);
        }
        finally
        {
            AiKnowledgeMetrics.RetrievalDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        }
    }

    /// <summary>检索主链路；外层只负责总耗时埋点。</summary>
    private async Task<AiKnowledgeRetrievalResult> RetrieveCoreAsync(AiKnowledgeRetrievalRequest request,
        RetrievalTraceCollector? trace, Dictionary<long, AiKnowledgeSimilarityBreakdown>? breakdowns,
        CancellationToken ct)
    {
        var knowledgeIds = request.KnowledgeIds.Distinct().ToArray();
        if (knowledgeIds.Length == 0 || string.IsNullOrWhiteSpace(request.Question))
        {
            return Empty();
        }
        if (!double.IsFinite(request.Config.Threshold) || request.Config.Threshold is < 0 or > 1)
        {
            throw new ServiceException("知识检索阈值配置无效");
        }
        var visibleKnowledgeIds = await (await accessGuard.ApplyVisibilityAsync(
                AiKnowledgeResourceAccess.ReadBit, ct))
            .Where(a => knowledgeIds.Contains(a.Id))
            .ToListAsync(a => a.Id, ct);
        if (visibleKnowledgeIds.Count == 0)
        {
            return Empty();
        }
        // 库级检索口径只影响查询期融合，不触发重建：向量权重缺省取全局，纯向量库不参与关键词通道。
        var retrievalSettings = (await repository.ListRetrievalSettingsAsync(visibleKnowledgeIds, ct))
            .ToDictionary(a => a.KnowledgeId);
        var weightByKnowledge = visibleKnowledgeIds.ToDictionary(
            id => id,
            id =>
            {
                var setting = retrievalSettings.GetValueOrDefault(id);
                // 纯向量库没有关键词通道，权重必须为 1；否则向量分被无谓缩放，与其他库的融合分不可比。
                if (setting?.VectorOnly == true)
                {
                    return 1d;
                }
                return Math.Clamp(setting?.VectorSimilarityWeight ?? ragOptions.Value.VectorSimilarityWeight,
                    0d, 1d);
            });
        var keywordKnowledgeIds = visibleKnowledgeIds
            .Where(id => retrievalSettings.GetValueOrDefault(id)?.VectorOnly != true)
            .ToArray();
        var health = await knowledgeCatalog.GetHealthAsync(visibleKnowledgeIds, ct);
        var unavailable = health.Where(item => !item.Exists || !item.Enabled).ToArray();
        if (unavailable.Length > 0)
        {
            throw new ServiceException($"知识库不可用：{string.Join("、", unavailable.Select(item => item.Name))}");
        }
        // 用户传入的 TopK 仍按上限钳制（配置值已在启动期校验），但截断必须告警：
        // 静默截断会让“为什么只返回 100 条”变成无法解释的黑盒（BUG-03）。
        var topK = Math.Clamp(request.Config.TopK, 1, AiRagOptions.MaxRetrievalCandidates);
        if (request.Config.TopK > topK)
        {
            Log.RetrievalCandidateCap(logger, "TopK", request.Config.TopK, topK);
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(ragOptions.Value.RetrievalTimeoutSeconds, 1, 120)));
        var targets = await repository.ListRetrievalTargetsAsync(visibleKnowledgeIds, timeout.Token);
        if (targets.Count == 0)
        {
            return Empty();
        }
        // 元数据过滤：只在已按知识库/权限收窄的文档范围内再收紧；过滤开关关闭时 fail-closed，
        // 不返回范围外结果。无元数据列的库不受影响（条件为空或未应用时行为不变）。
        IReadOnlyCollection<long>? allowedDocumentIds = null;
        if (request.MetadataFilter is { Conditions.Count: > 0 })
        {
            // 先校验再求值：非法字段/操作符/枚举取值直接 400，避免"条件写了但静默不生效"。
            AiMetadataFilterValidator.ValidateOrThrow(request.MetadataFilter,
                visibleKnowledgeIds
                    .Select(id => retrievalSettings.GetValueOrDefault(id)?.MetadataSchemaJson)
                    .Where(json => !string.IsNullOrWhiteSpace(json))
                    .ToArray());
            if (!ragOptions.Value.MetadataFilterEnabled)
            {
                trace?.AddStage("metadata_filter", targets.Count, 0, "元数据过滤总开关已关闭");
                return Empty();
            }
            var metadataRows = await repository.ListDocumentMetadataAsync(visibleKnowledgeIds, null, timeout.Token);
            var filterResult = MetadataFilterEvaluator.Evaluate(metadataRows, request.MetadataFilter,
                request.MetadataKeys);
            if (filterResult.Applied)
            {
                trace?.AddStage("metadata_filter", targets.Count, filterResult.DocumentIds.Count);
                if (filterResult.DocumentIds.Count == 0)
                {
                    return Empty();
                }
                var allowed = filterResult.DocumentIds.ToHashSet();
                targets = targets.Where(target => allowed.Contains(target.DocumentId)).ToArray();
                allowedDocumentIds = allowed;
                if (targets.Count == 0)
                {
                    return Empty();
                }
            }
        }
        var rankings = new List<IReadOnlyList<AiVectorMatch>>();
        var queryVectors = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        // 原问题 + 扩展变体；关键词通道只跑原问题（避免组合爆炸）。
        var queries = BuildQueries(request);
        var models = await modelCatalog.ListAsync(targets.Select(a => a.Target.EmbeddingModelKey).Distinct().ToArray(),
            timeout.Token);
        var modelMap = models.ToDictionary(a => a.ModelKey);
        // 查询向量只算一次：降级重试复用同一批向量，不重复调用 embedding。
        var embeddedByModel = new Dictionary<string, IReadOnlyList<ReadOnlyMemory<float>>>(StringComparer.Ordinal);
        foreach (var modelGroup in targets.GroupBy(a => a.Target.EmbeddingModelKey))
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (!modelMap.TryGetValue(modelGroup.Key, out var model) || !model.Enabled || model.Dimension is not > 0)
            {
                throw new ServiceException("知识库 Embedding 模型不可用");
            }
            var embedded = await EmbedQueriesAsync(modelGroup.Key, model.Dimension.Value, queries, timeout.Token);
            embeddedByModel[modelGroup.Key] = embedded;
            // MMR 只用原问题的向量（变体向量与原问题语义等价但空间位置不同，混用会污染多样性选择）。
            queryVectors[modelGroup.Key] = embedded[0];
        }

        async Task SearchVectorsAsync(double threshold, int limit, List<IReadOnlyList<AiVectorMatch>> sink,
            string channelPrefix = "")
        {
            foreach (var modelGroup in targets.GroupBy(a => a.Target.EmbeddingModelKey))
            {
                timeout.Token.ThrowIfCancellationRequested();
                var model = modelMap[modelGroup.Key];
                var embedded = embeddedByModel[modelGroup.Key];
                foreach (var storeGroup in modelGroup.GroupBy(a => (a.Target.Provider, a.Target.Collection,
                             a.Target.Dimension)))
                {
                    var first = storeGroup.First();
                    if (first.Target.Dimension != model.Dimension)
                    {
                        throw new ServiceException("知识向量维度与冻结目标不一致");
                    }
                    try
                    {
                        var store = await vectorStoreResolver.ResolveAsync(first.Target, timeout.Token);
                        var generations = storeGroup.ToDictionary(a => a.DocumentId, a => a.Generation);
                        var channelHits = 0;
                        foreach (var queryVector in embedded)
                        {
                            timeout.Token.ThrowIfCancellationRequested();
                            var found = await store.SearchAsync(first.Target.Collection, queryVector, limit,
                                new AiVectorFilter(storeGroup.Select(a => a.KnowledgeId).Distinct().ToArray(),
                                    generations.Keys.ToArray(), generations), timeout.Token);
                            var kept = found.Where(a => a.Score >= threshold).ToArray();
                            AiKnowledgeMetrics.VectorRecallCount.Add(kept.Length);
                            sink.Add(kept);
                            channelHits += kept.Length;
                        }
                        // 一个向量存储一条通道；多查询变体的命中数合并计入（同通道内不做区分）。
                        trace?.AddChannel(
                            $"{channelPrefix}{RetrievalTraceCollector.VectorChannelPrefix}:{modelGroup.Key}:{first.Target.Collection}",
                            channelHits);
                    }
                    catch (OperationCanceledException) when (timeout.Token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        AiKnowledgeMetrics.RetrievalUnavailableCount.Add(1);
                        // 对外只暴露稳定文案，内部原因（SQL/连接/维度）必须进日志，否则线上无法定位。
                        Log.LogVectorSearchFailed(logger, modelGroup.Key, first.Target.Collection, ex);
                        throw new ServiceException("retrieval_unavailable", "知识检索服务暂不可用", 503);
                    }
                }
            }
        }

        var keywordLimit = Math.Clamp(ragOptions.Value.HybridSearchCandidateLimit, 1,
            AiRagOptions.MaxRetrievalCandidates);
        var keywordEnabled = ragOptions.Value.HybridSearchEnabled && keywordKnowledgeIds.Length > 0;
        var keywordMatches = new List<AiVectorMatch>();
        // 调试分解数据（仅测试模式）：向量/关键词各自的最高原始分，融合分取最终候选分。
        var vectorDebugScores = new Dictionary<long, double>();
        var termDebugScores = new Dictionary<long, double>();
        void CollectChannelScores()
        {
            foreach (var match in rankings.SelectMany(static list => list))
            {
                vectorDebugScores[match.ChunkId] = Math.Max(
                    vectorDebugScores.GetValueOrDefault(match.ChunkId), match.Score);
            }
            foreach (var match in keywordMatches)
            {
                termDebugScores[match.ChunkId] = Math.Max(
                    termDebugScores.GetValueOrDefault(match.ChunkId), match.Score);
            }
        }
        async Task RecallKeywordsAsync(int limit, string channelPrefix = "")
        {
            if (!keywordEnabled)
            {
                return;
            }
            var matches = await RecallByKeywordAsync(keywordKnowledgeIds, request.Question, trace, timeout.Token,
                allowedDocumentIds, limit, channelPrefix);
            if (matches.Count > 0)
            {
                AiKnowledgeMetrics.KeywordRecallCount.Add(matches.Count);
                keywordMatches.AddRange(matches);
            }
        }

        await SearchVectorsAsync(request.Config.Threshold, topK, rankings);
        if (keywordEnabled)
        {
            await RecallKeywordsAsync(keywordLimit);
        }
        else
        {
            trace?.AddChannel(RetrievalTraceCollector.KeywordChannel, 0,
                ragOptions.Value.HybridSearchEnabled ? "可见知识库均为纯向量模式" : "混合检索未启用");
        }

        // 空结果三级降级：首轮为空 → 放宽阈值/TopK 重试 → 仍空且混合检索生效时纯向量兜底（丢弃关键词通道、阈值归零）。
        if (rankings.Sum(a => a.Count) + keywordMatches.Count == 0 && ragOptions.Value.EmptyRetryEnabled)
        {
            var retryThreshold = Math.Max(0d,
                request.Config.Threshold * Math.Clamp(ragOptions.Value.EmptyRetryThresholdFactor, 0d, 1d));
            var retryTopK = Math.Clamp(topK * Math.Clamp(ragOptions.Value.EmptyRetryTopKFactor, 1, 5), 1,
                AiRagOptions.MaxRetrievalCandidates);
            var retryKeywordLimit = Math.Clamp(keywordLimit * Math.Clamp(ragOptions.Value.EmptyRetryTopKFactor, 1, 5),
                1, AiRagOptions.MaxRetrievalCandidates);
            // 参数都没放宽时重试只会重跑同一批查询，必然仍为空；直接跳过，不白跑一轮向量检索。
            if (retryThreshold < request.Config.Threshold || retryTopK > topK
                || keywordEnabled && retryKeywordLimit > keywordLimit)
            {
                await SearchVectorsAsync(retryThreshold, retryTopK, rankings, RetryChannelPrefix);
                await RecallKeywordsAsync(retryKeywordLimit, RetryChannelPrefix);
                var recovered = rankings.Sum(a => a.Count) + keywordMatches.Count;
                trace?.AddStage("degraded_retry", 0, recovered,
                    $"放宽阈值：阈值 {request.Config.Threshold:0.##}→{retryThreshold:0.##}，TopK {topK}→{retryTopK}");
                // 纯向量兜底只在关键词通道确实参与过时才有意义：丢弃关键词约束、阈值归零再搜一次向量。
                if (recovered == 0 && keywordEnabled && retryThreshold > 0)
                {
                    await SearchVectorsAsync(0d, retryTopK, rankings, RetryChannelPrefix + "vector:");
                    AiKnowledgeMetrics.EmptyRetryVectorFallbackCount.Add(1);
                    recovered = rankings.Sum(a => a.Count) + keywordMatches.Count;
                    trace?.AddStage("degraded_retry", 0, recovered, "纯向量兜底：丢弃关键词通道，阈值归零");
                }
                else if (recovered == 0)
                {
                    trace?.AddStage("degraded_retry", 0, 0, keywordEnabled
                        ? "阈值已归零，无需纯向量兜底"
                        : "可见知识库均为纯向量模式，跳过纯向量兜底");
                }
                if (recovered > 0)
                {
                    AiKnowledgeMetrics.EmptyRetryRecoveredCount.Add(1);
                }
            }
            else
            {
                trace?.AddStage("degraded_retry", 0, 0, "阈值已为下限且候选数已达上限，重试无意义");
            }
        }

        CollectChannelScores();

        // 显式配置了模型但部署总开关关闭时，rerankKey 置空走融合顺序；trace 文案需与“未配置”区分开。
        var configuredRerankKey = request.Config.RerankModelKey?.Trim();
        var rerankKey = ragOptions.Value.RerankEnabled ? configuredRerankKey : null;
        var rerankSkipNote = !string.IsNullOrEmpty(rerankKey)
            ? null
            : string.IsNullOrEmpty(configuredRerankKey)
                ? "未配置重排模型，按融合顺序截断"
                : "重排总开关已关闭，按融合顺序截断";
        var candidateLimit = string.IsNullOrEmpty(rerankKey)
            ? topK
            : Math.Clamp(Math.Max(topK, ragOptions.Value.RerankCandidateLimit), 1,
                AiRagOptions.MaxRetrievalCandidates);
        var fusionMode = AiRagOptions.NormalizeFusionMode(ragOptions.Value.FusionMode);
        IReadOnlyList<AiVectorMatch> best;
        if (fusionMode == AiRagOptions.FusionModeRrf)
        {
            var allRankings = new List<IReadOnlyList<AiVectorMatch>>(rankings);
            if (keywordMatches.Count > 0)
            {
                allRankings.Add(keywordMatches);
            }
            best = AiVectorRrf.Fuse(allRankings, candidateLimit);
        }
        else
        {
            best = AiVectorWeightedFusion.Fuse(keywordMatches, rankings, weightByKnowledge, candidateLimit);
        }
        AiKnowledgeMetrics.FusedCount.Add(best.Count);
        trace?.AddStage("fusion", rankings.Sum(a => a.Count) + keywordMatches.Count, best.Count, fusionMode);
        if (best.Count == 0)
        {
            return Empty();
        }
        var rows = await repository.ListReadyCitationRowsAsync(best.Select(a => a.ChunkId).ToArray(), timeout.Token);
        if (rows.Count == 0)
        {
            return Empty();
        }
        var rowMap = rows.ToDictionary(a => a.ChunkId);
        var candidates = best.Where(a => rowMap.ContainsKey(a.ChunkId))
            .Select(a => (Row: rowMap[a.ChunkId], Score: a.Score))
            .ToArray();
        if (candidates.Length == 0)
        {
            return Empty();
        }
        // 库级 rank feature：按「融合分 + 标签相似度 + 块重要度」重排候选；失败按融合原序继续，不阻断检索。
        var rankFeatureKnowledgeIds = visibleKnowledgeIds
            .Where(id => retrievalSettings.GetValueOrDefault(id)?.RankFeatureEnabled == true)
            .ToArray();
        if (rankFeatureKnowledgeIds.Length > 0)
        {
            try
            {
                var importantFields = new Dictionary<long, IReadOnlyList<AiMetadataField>>();
                foreach (var knowledgeId in rankFeatureKnowledgeIds)
                {
                    var fields = AiKnowledgeMetadataSchema
                        .Parse(retrievalSettings[knowledgeId].MetadataSchemaJson)
                        .Where(field => field.Important)
                        .ToArray();
                    if (fields.Length > 0)
                    {
                        importantFields[knowledgeId] = fields;
                    }
                }
                IReadOnlyDictionary<long, double> tagScores = importantFields.Count == 0
                    ? new Dictionary<long, double>()
                    : RankFeature.ComputeTagScores(request.Question, importantFields,
                        await repository.ListDocumentMetadataAsync(rankFeatureKnowledgeIds,
                            candidates.Select(a => a.Row.DocumentId).Distinct().ToArray(), timeout.Token));
                var before = candidates.Length;
                candidates = RankFeature.Boost(candidates, tagScores, ragOptions.Value.RankFeature).ToArray();
                trace?.AddStage("rank_feature", before, candidates.Length, importantFields.Count == 0
                    ? "无重要标签声明，仅块重要度加权"
                    : "标签相似度与块重要度加权");
            }
            catch (OperationCanceledException) when (timeout.Token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogRankFeatureFallback(logger, ex);
                trace?.AddStage("rank_feature", candidates.Length, candidates.Length, "rank feature 计算失败，按融合顺序");
            }
        }
        var ordered = (string.IsNullOrEmpty(rerankKey)
            ? candidates.Take(topK)
            : await RerankAsync(rerankKey, request.Question, candidates, topK, trace, timeout.Token, ct)).ToList();
        trace?.AddStage("rerank", candidates.Length, ordered.Count, rerankSkipNote);
        if (breakdowns is not null)
        {
            foreach (var candidate in ordered)
            {
                breakdowns[candidate.Row.ChunkId] = new AiKnowledgeSimilarityBreakdown(
                    termDebugScores.GetValueOrDefault(candidate.Row.ChunkId),
                    vectorDebugScores.GetValueOrDefault(candidate.Row.ChunkId),
                    candidate.Score);
            }
        }

        ordered = await ApplyPostRetrievalAsync(ordered,
            queryVectors.Count == 1 ? queryVectors.Values.First() : null, trace, timeout.Token);
        if (ordered.Count == 0)
        {
            return Empty();
        }

        // 父子检索提升：命中子块喂父块正文、引用仍指向子块；父行读取失败退回子块原文，不阻断检索。
        // BUG-01 / PRD-25 §4.1.3：空正文占位块（纯图形/空表）可召回但不可引用——它的“内容”是机器描述，
        // 当作原文回链就等于让答案引用模型编的话。这里整条跳过，与引用绑定的可见性查询口径一致。
        var citable = ordered.Where(a => !string.IsNullOrWhiteSpace(a.Row.Content)).ToArray();
        if (citable.Length < ordered.Count)
        {
            trace?.AddStage("citation_empty_content", ordered.Count, citable.Length,
                "空正文语义占位块已跳过，不作为引用");
        }

        IReadOnlyList<PromotedKnowledgeCandidate> promoted = citable
            .Select(a => new PromotedKnowledgeCandidate(a.Row, a.Score, a.Row.Content, 1))
            .ToArray();
        var groupedRows = citable.Where(a => !string.IsNullOrEmpty(a.Row.ParentKey))
            .Select(a => a.Row)
            .ToArray();
        if (groupedRows.Length > 0)
        {
            IReadOnlyDictionary<(long DocumentId, string ParentKey), string> parents;
            try
            {
                parents = await repository.ListParentContentsAsync(
                    groupedRows.Select(a => a.DocumentId).Distinct().ToArray(),
                    groupedRows.Select(a => a.ParentKey!).Distinct().ToArray(), timeout.Token);
            }
            catch (Exception) when (!timeout.Token.IsCancellationRequested)
            {
                parents = new Dictionary<(long DocumentId, string ParentKey), string>();
                trace?.AddStage("retrieval_by_children", ordered.Count, ordered.Count,
                    "父行读取失败，退回子块正文");
            }

            if (parents.Count > 0)
            {
                promoted = RetrievalByChildren.Promote(citable, parents);
                trace?.AddStage("retrieval_by_children", ordered.Count, promoted.Count,
                    promoted.Any(a => a.ChildCount > 1) ? "命中子块已提升为父块" : null);
            }
        }

        var budget = Math.Clamp(request.MaxContextChars, 500, 200_000);
        var context = new StringBuilder("<knowledge_context>");
        var citations = new List<AiChatCitation>();
        // 与引用同序的正文块：上层按作用域白名单重建上下文时以此为准（BUG-06）。
        var contextBlocks = new List<AiKnowledgeContextBlock>();
        var citationNo = 0;
        var contextTokens = 0L;
        var tokenTrimmed = false;
        foreach (var candidate in promoted)
        {
            var (row, score, feed) = (candidate.Row, candidate.Score, candidate.Feed);
            var index = ++citationNo;
            // token 预算（PRD F5.1）：候选已按分数降序，从低分端裁剪；至少保留一条，避免全部裁掉后上下文为空。
            if (ragOptions.Value.CitationContextTokenBudget > 0 && citations.Count > 0
                && contextTokens + row.TokenCount > ragOptions.Value.CitationContextTokenBudget)
            {
                citationNo--;
                tokenTrimmed = true;
                break;
            }
            var prefix = $"[ID:{index}] 知识库：{row.KnowledgeName}；文件：{row.FileName}\n";
            var remaining = budget - context.Length;
            var feedLength = Math.Min(feed.Length, remaining - prefix.Length - 30);
            if (feedLength <= 0)
            {
                citationNo--;
                break;
            }
            var body = feed[..feedLength];
            // 引用片段只取正文部分（去掉面包屑/重叠前缀），否则前端高亮区间与片段错位。
            var bodyText = row.PrefixText.Length > 0
                           && row.Content.StartsWith(row.PrefixText, StringComparison.Ordinal)
                ? row.Content[row.PrefixText.Length..]
                : row.Content;
            var snippet = bodyText.Length <= body.Length ? bodyText : bodyText[..body.Length];
            context.Append(prefix).Append(body).Append('\n');
            contextTokens += row.TokenCount;
            contextBlocks.Add(new AiKnowledgeContextBlock(citations.Count, body));
            // 高亮区间在服务端按检索词计算并合并（PRD-25 §4.6.1）；前端只渲染，避免两套切分口径漂移。
            var highlights = AiSnippetHighlighter.Compute(
                snippet, AiKnowledgeKeywordSearch.Tokenize(request.Question));
            citations.Add(new AiChatCitation(row.KnowledgeId, row.KnowledgeName, row.DocumentId,
                row.FileName, row.ChunkId, row.ChunkNo, snippet, score, row.DocumentCode,
                row.StartPosition, row.EndPosition, row.Heading, row.Page,
                row.Top, row.Left, highlights.Count == 0 ? null : highlights));
        }
        // 上下文装配阶段的候选流失（字符/token 预算裁剪）同样要能被排障看到。
        trace?.AddStage("context", promoted.Count, citations.Count,
            citations.Count < promoted.Count ? (tokenTrimmed ? "token预算裁剪" : "字符预算裁剪") : null);
        if (citations.Count > 0)
        {
            context.Append("</knowledge_context>");
            AiKnowledgeMetrics.ContextTokens.Record(contextTokens);
        }
        return citations.Count == 0
            ? Empty()
            : new AiKnowledgeRetrievalResult([new AiChatHistoryMessage("system", context.ToString())], citations,
                contextBlocks);
    }

    /// <summary>
    /// 本次检索实际要向量化的查询集合 = 原问题 + 调用方给定的扩展变体（去重、去空白、保持顺序）。
    /// 变体由对话侧生成后经 <c>AiKnowledgeRetrievalRequest.AlternativeQueries</c> 传入——
    /// 知识模块不能依赖 Application 层的 <c>IQueryExpander</c>，因此只消费字符串，不负责生成。
    /// </summary>
    private static List<string> BuildQueries(AiKnowledgeRetrievalRequest request)
    {
        var queries = new List<string> { request.Question };
        if (request.AlternativeQueries is not { Count: > 0 })
        {
            return queries;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { request.Question };
        foreach (var alternative in request.AlternativeQueries)
        {
            var text = alternative?.Trim();
            if (!string.IsNullOrEmpty(text) && seen.Add(text))
            {
                queries.Add(text);
            }
        }

        return queries;
    }

    /// <summary>
    /// 批量向量化查询：先查 <see cref="IEmbeddingCache"/>（命中且维度一致才采用），未命中的一并送 embedding，
    /// 成功后回填缓存。缓存缺失/异常一律当作未命中，embedding 失败仍按原语义抛 <see cref="ServiceException"/>。
    /// </summary>
    private async Task<ReadOnlyMemory<float>[]> EmbedQueriesAsync(string modelKey, int dimension,
        List<string> queries, CancellationToken ct)
    {
        var vectors = new ReadOnlyMemory<float>[queries.Count];
        var pending = new List<int>(queries.Count);
        if (embeddingCache is null)
        {
            for (var i = 0; i < queries.Count; i++)
            {
                pending.Add(i);
            }
        }
        else
        {
            IReadOnlyDictionary<string, ReadOnlyMemory<float>> cached;
            try
            {
                cached = await embeddingCache.GetManyAsync(modelKey, queries, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogEmbeddingCacheReadFailed(logger, modelKey, ex);
                cached = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
            }

            for (var i = 0; i < queries.Count; i++)
            {
                // 维度不符的缓存项一律作废（模型更换后旧向量不可复用）。
                if (cached.TryGetValue(queries[i], out var vector) && vector.Length == dimension)
                {
                    vectors[i] = vector;
                }
                else
                {
                    pending.Add(i);
                }
            }
        }

        if (pending.Count == 0)
        {
            return vectors;
        }

        var startedAt = Stopwatch.GetTimestamp();
        var embedded = await embeddingClient.EmbedAsync(modelKey,
            pending.Select(index => queries[index]).ToArray(), ct);
        AiKnowledgeMetrics.EmbedDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        if (embedded.Vectors.Count != pending.Count)
        {
            throw new ServiceException("Embedding 返回数量与请求不一致");
        }

        var fresh = new Dictionary<string, ReadOnlyMemory<float>>(pending.Count, StringComparer.Ordinal);
        for (var k = 0; k < pending.Count; k++)
        {
            var vector = embedded.Vectors[k];
            if (vector.Length != dimension)
            {
                throw new ServiceException("Embedding 返回维度与知识库配置不一致");
            }

            vectors[pending[k]] = vector;
            fresh[queries[pending[k]]] = vector;
        }

        if (embeddingCache is not null)
        {
            try
            {
                await embeddingCache.SetManyAsync(modelKey, fresh, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogEmbeddingCacheWriteFailed(logger, modelKey, ex);
            }
        }

        return vectors;
    }

    /// <summary>关键词通道：数据库全文检索（SQLite FTS5 / PostgreSQL pg_trgm）或 LIKE 粗筛 + 内存打分；失败只影响召回率，不影响向量主链路。</summary>
    private async Task<IReadOnlyList<AiVectorMatch>> RecallByKeywordAsync(IReadOnlyCollection<long> knowledgeIds,
        string question, RetrievalTraceCollector? trace, CancellationToken ct,
        IReadOnlyCollection<long>? documentIds = null, int? limitOverride = null, string channelPrefix = "")
    {
        var tokens = AiKnowledgeKeywordSearch.Tokenize(question);
        if (tokens.Count == 0)
        {
            trace?.AddChannel(channelPrefix + RetrievalTraceCollector.KeywordChannel, 0, "问题没有可用检索词");
            return [];
        }
        try
        {
            var limit = Math.Clamp(limitOverride ?? ragOptions.Value.HybridSearchCandidateLimit, 1,
                AiRagOptions.MaxRetrievalCandidates);
            var candidates = await repository.ListKeywordChunksAsync(knowledgeIds, tokens, limit * 2, question,
                documentIds, ct);
            var ranked = AiKnowledgeKeywordSearch.Rank(candidates, tokens, limit,
                ragOptions.Value.KeywordChannelWeight);
            var channel = channelPrefix + RetrievalTraceCollector.KeywordChannel;
            trace?.AddChannel(channel, ranked.Count);
            if (ranked.Count > 0)
            {
                // 子通道让召回测试面板能看到"是正文命中还是关键词/问题命中"。
                trace?.AddChannel(channel + ":content",
                    ranked.Count(a => a.Source == AiKnowledgeKeywordSearch.SourceContent));
                trace?.AddChannel(channel + ":keyword",
                    ranked.Count(a => a.Source == AiKnowledgeKeywordSearch.SourceKeyword));
                trace?.AddChannel(channel + ":question",
                    ranked.Count(a => a.Source == AiKnowledgeKeywordSearch.SourceQuestion));
            }
            return ranked;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AiKnowledgeMetrics.KeywordFallbackCount.Add(1);
            Log.LogKeywordRecallFailed(logger, ex);
            trace?.AddChannel(channelPrefix + RetrievalTraceCollector.KeywordChannel, 0,
                "关键词召回失败，已退化为纯向量检索");
            return [];
        }
    }

    /// <summary>
    /// Rerank 重排：送排前先做术语加权（正文 + 标题×2 + 关键词×5 + 问题×6）与体积收敛（单条截断 + 总量预算），
    /// 送排候选按重排分数降序；未送排或模型未返回的候选保留融合分数排在其后，不直接丢弃；
    /// 模型缺失、类型不符或调用失败时整体降级为融合原顺序。
    /// </summary>
    private async Task<(AiKnowledgeCitationRow Row, double Score)[]> RerankAsync(string modelKey, string question,
        (AiKnowledgeCitationRow Row, double Score)[] candidates, int topK,
        RetrievalTraceCollector? trace, CancellationToken timeoutToken, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var (inputs, indexes, trimmed) = AiRerankInputBudget.Build(
                candidates.Select(a => AiRerankTermWeighting.Build(a.Row)).ToArray(),
                ragOptions.Value.RerankMaxCharsPerDocument,
                ragOptions.Value.RerankMaxTotalChars);
            if (trimmed)
            {
                AiKnowledgeMetrics.RerankInputTrimmedCount.Add(1);
                Log.LogRerankInputTrimmed(logger, candidates.Length, inputs.Count);
                trace?.AddStage("rerankInput", candidates.Length, inputs.Count, "单条截断或总量预算收敛");
            }

            if (inputs.Count == 0)
            {
                return candidates.Take(topK).ToArray();
            }

            var result = await rerankClient.RerankAsync(modelKey, question, inputs.ToArray(),
                Math.Min(topK, inputs.Count), timeoutToken);
            AiKnowledgeMetrics.RerankDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            // 送排数组是候选的子集，重排返回的下标先经 indexes 映射回原始候选下标，再按候选去重取最高分。
            var scores = new Dictionary<int, double>();
            foreach (var item in result.Items)
            {
                if (item.Index < 0 || item.Index >= indexes.Count)
                {
                    continue;
                }

                var candidateIndex = indexes[item.Index];
                if (!scores.TryGetValue(candidateIndex, out var score) || item.Score > score)
                {
                    scores[candidateIndex] = item.Score;
                }
            }

            if (scores.Count == 0)
            {
                return candidates.Take(topK).ToArray();
            }

            // reranker 分数量纲随服务而变（0..1 / 0..100 / 对数几率），先归一化到 [0,1] 再与融合分比较，
            // 保证「换 rerank 模型不改变排序口径」；未送排候选仍按融合分兜底排在已送排之后（PRD-25 §4.5）。
            IReadOnlyDictionary<int, double> normalizedScores = AiRerankScoreNormalizer.Normalize(scores);
            return candidates
                .Select((item, index) => (item, index))
                .OrderByDescending(pair => normalizedScores.ContainsKey(pair.index))
                .ThenByDescending(pair => normalizedScores.GetValueOrDefault(pair.index, double.NegativeInfinity))
                .ThenByDescending(pair => pair.item.Score)
                .ThenBy(pair => pair.item.Row.ChunkId)
                .Take(topK)
                .Select(pair => (pair.item.Row,
                    normalizedScores.TryGetValue(pair.index, out var score) ? Math.Max(score, 0d) : pair.item.Score))
                .ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AiKnowledgeMetrics.RerankFallbackCount.Add(1);
            Log.LogRerankFallback(logger, modelKey, ex);
            return candidates.Take(topK).ToArray();
        }
    }

    private static AiKnowledgeRetrievalResult Empty() => new([], []);

    /// <summary>按候选顺序对齐本地已存向量；缺失一律以空向量占位（去重/MMR 内会按相似度 0 处理）。</summary>
    private static ReadOnlyMemory<float>[] BuildVectors(
        IReadOnlyList<(AiKnowledgeCitationRow Row, double Score)> ordered,
        IReadOnlyDictionary<long, ReadOnlyMemory<float>> vectors)
        => ordered
            .Select(a => vectors.TryGetValue(a.Row.ChunkId, out var vector)
                ? vector
                : ReadOnlyMemory<float>.Empty)
            .ToArray();

    /// <summary>
    /// 检索后处理链：余弦去重 → token 上下文预算 → Lost-in-the-Middle。
    /// <para>
    /// 顺序遵循评审修订（方案 §4.3）：预算必须早于重排——预算从排名尾部整块丢弃，若先重排，
    /// Lost-in-the-Middle 把弱块放到中段，预算会按位置丢中段块而非最低排名块。
    /// 全程受 <c>Ai:Rag</c> 开关控制，关闭时与现状一致；任一环节异常降级为原顺序（记 Warning），
    /// 不影响检索主链路。去重复用本地已存向量，不重复调用 embedding。
    /// </para>
    /// </summary>
    private async Task<List<(AiKnowledgeCitationRow Row, double Score)>> ApplyPostRetrievalAsync(
        List<(AiKnowledgeCitationRow Row, double Score)> ordered, ReadOnlyMemory<float>? mmrQuery,
        RetrievalTraceCollector? trace, CancellationToken ct)
    {
        if (ordered.Count <= 1)
        {
            trace?.AddStage("postRetrieval", ordered.Count, ordered.Count, "候选不足 2 条，跳过后处理");
            return ordered;
        }

        var original = ordered;
        try
        {
            var rag = ragOptions.Value;
            IReadOnlyDictionary<long, ReadOnlyMemory<float>>? vectorMap = null;
            if (rag.EnableRedundancyFilter || rag.EnableMmr)
            {
                vectorMap = await repository.ListChunkVectorsAsync(
                    ordered.Select(a => a.Row.ChunkId).Distinct().ToArray(), ct);
            }

            if (rag.EnableRedundancyFilter)
            {
                var before = ordered.Count;
                var keep = RedundancyFilter.ComputeKeepMask(
                    BuildVectors(ordered, vectorMap!), rag.RedundancyThreshold);
                var dropped = keep.Count(static k => !k);
                if (dropped > 0)
                {
                    AiKnowledgeMetrics.RedundancyDroppedCount.Add(dropped);
                    Log.LogRedundancyDropped(logger, dropped, ordered.Count);
                    ordered = ordered.Where((_, index) => keep[index]).ToList();
                }

                trace?.AddStage("redundancy", before, ordered.Count);

                if (ordered.Count <= 1)
                {
                    return ordered;
                }
            }

            if (rag.EnableMmr && ordered.Count > 1)
            {
                var before = ordered.Count;
                if (mmrQuery is { } queryVector)
                {
                    var order = MmrSelector.Select(
                        BuildVectors(ordered, vectorMap!), queryVector, ordered.Count, rag.MmrLambda);
                    ordered = order.Select(index => ordered[index]).ToList();
                    trace?.AddStage("mmr", before, ordered.Count, "仅重排，不改变候选数");
                }
                else
                {
                    // 多 embedding 模型混合：向量空间不一致，MMR 无意义，跳过。
                    AiKnowledgeMetrics.MmrSkippedCount.Add(1);
                    Log.LogMmrSkippedMultiModel(logger);
                    trace?.AddStage("mmr", before, before, "多 Embedding 模型混用，已跳过");
                }
            }

            if (rag.MaxContextTokens > 0)
            {
                var before = ordered.Count;
                var keep = ContextBudget.ComputeKeepMask(
                    ordered.Select(a => a.Row.TokenCount).ToArray(), rag.MaxContextTokens);
                var dropped = keep.Count(static k => !k);
                if (dropped > 0)
                {
                    AiKnowledgeMetrics.BudgetDroppedCount.Add(dropped);
                    Log.LogContextBudgetDropped(logger, dropped, ordered.Count);
                    ordered = ordered.Where((_, index) => keep[index]).ToList();
                }

                trace?.AddStage("budget", before, ordered.Count);

                if (ordered.Count == 0)
                {
                    return ordered;
                }
            }

            if (rag.EnableLostInMiddle)
            {
                ordered = LostInTheMiddle.Reorder(ordered).ToList();
                trace?.AddStage("lostInMiddle", ordered.Count, ordered.Count, "仅重排，不改变候选数");
            }

            return ordered;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogPostRetrievalFallback(logger, ex);
            return original;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "检索参数 {Parameter} 请求值 {Requested} 超出系统上限，已按 {Actual} 执行（BUG-03：不再静默截断）")]
        public static partial void RetrievalCandidateCap(ILogger logger, string parameter, int requested, int actual);

        [LoggerMessage(Level = LogLevel.Error, Message = "向量检索失败，已按服务不可用处理：模型 {ModelKey}，集合 {Collection}")]
        public static partial void LogVectorSearchFailed(ILogger logger, string? modelKey, string collection,
            Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "关键词召回失败，已退化为纯向量检索")]
        public static partial void LogKeywordRecallFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Rerank 模型 {ModelKey} 重排失败，已退化为融合原顺序")]
        public static partial void LogRerankFallback(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "rank feature 计算失败，已按融合顺序继续检索")]
        public static partial void LogRankFeatureFallback(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "重排输入超出模型预算，已从 {Total} 条候选收敛为 {Kept} 条送排")]
        public static partial void LogRerankInputTrimmed(ILogger logger, int total, int kept);

        [LoggerMessage(Level = LogLevel.Debug, Message = "检索去重丢弃 {Dropped} 个近重复分段（共 {Total}）")]
        public static partial void LogRedundancyDropped(ILogger logger, int dropped, int total);

        [LoggerMessage(Level = LogLevel.Debug, Message = "上下文 token 预算丢弃 {Dropped} 个低排名分段（共 {Total}）")]
        public static partial void LogContextBudgetDropped(ILogger logger, int dropped, int total);

        [LoggerMessage(Level = LogLevel.Warning, Message = "检索后处理失败，已退化为融合原顺序")]
        public static partial void LogPostRetrievalFallback(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "检索命中多个 Embedding 模型，向量空间不一致，已跳过 MMR")]
        public static partial void LogMmrSkippedMultiModel(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 读取失败，已按未命中处理")]
        public static partial void LogEmbeddingCacheReadFailed(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 写入失败，不影响本次检索")]
        public static partial void LogEmbeddingCacheWriteFailed(ILogger logger, string? modelKey, Exception exception);
    }
}
