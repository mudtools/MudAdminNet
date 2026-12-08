using System.Diagnostics;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application;

/// <summary>
/// 知识检索实现。
/// <para>
/// <b>权限口径</b>：知识库是资源级授权对象。检索前先按当前用户的 <c>read</c> 可见性收紧
/// Agent 绑定的知识库集合，再进入召回；上下文与引用均由同一批可见目标产生，避免
/// "列表不可见但对话可读"的越权。历史会话引用另由 <c>IAiCitationAccessChecker</c> 复核。
/// </para>
/// <para>
/// <b>召回链路</b>：向量召回（多模型/多存储）+ 关键词召回（本地分段 LIKE 粗筛后内存打分）
/// 一并进入 RRF 融合；智能体配置了 Rerank 模型且总开关开启时，对融合后的候选做重排，
/// 未配置、模型不可用或调用失败均降级为融合原顺序。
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
        var result = await RetrieveWithTraceAsync(new AiKnowledgeRetrievalRequest(
            0,
            0,
            0,
            request.Query,
            request.KnowledgeIds,
            new AiAgentKnowledgeConfig(true, request.TopK, request.Threshold, null, false, null,
                request.RerankModelKey),
            12_000, null, request.MetadataFilter, request.MetadataKeys), trace, ct);
        var citationChunkIds = result.Citations.Select(citation => citation.ChunkId).Distinct().ToArray();
        IReadOnlyList<AiKnowledgeCitationRow> rows = citationChunkIds.Length == 0
            ? []
            : await repository.ListReadyCitationRowsAsync(citationChunkIds, ct);
        var rowMap = rows.ToDictionary(row => row.ChunkId);
        var items = result.Citations
            .Select(citation =>
            {
                rowMap.TryGetValue(citation.ChunkId, out var row);
                return new AiKnowledgePreviewItem(citation.KnowledgeId, citation.KnowledgeName,
                    citation.DocumentId, citation.DocumentCode ?? "", citation.FileName, citation.ChunkId,
                    citation.ChunkNo, citation.Snippet, citation.Score,
                    row?.StartPosition ?? 0, row?.EndPosition ?? 0, row?.Heading, row?.Page);
            })
            .ToArray();
        return new AiKnowledgePreviewVo(items, (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
            trace?.Build());
    }

    public Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        CancellationToken ct = default)
        => RetrieveWithTraceAsync(request, null, ct);

    /// 带链路调试采集的检索入口，仅供预览使用；<paramref name="trace"/> 为 null 时与对外入口等价。</summary>
    internal async Task<AiKnowledgeRetrievalResult> RetrieveWithTraceAsync(AiKnowledgeRetrievalRequest request,
        RetrievalTraceCollector? trace, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            return await RetrieveCoreAsync(request, trace, ct);
        }
        finally
        {
            AiKnowledgeMetrics.RetrievalDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        }
    }

    /// <summary>检索主链路；外层只负责总耗时埋点。</summary>
    private async Task<AiKnowledgeRetrievalResult> RetrieveCoreAsync(AiKnowledgeRetrievalRequest request,
        RetrievalTraceCollector? trace, CancellationToken ct)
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
        var unavailable = await knowledgeCatalog.FindUnavailableAsync(visibleKnowledgeIds, ct);
        if (unavailable.Count > 0)
        {
            throw new ServiceException($"智能体绑定的知识库不可用：{string.Join("、", unavailable)}");
        }
        var topK = Math.Clamp(request.Config.TopK, 1, 100);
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
                    catch (Exception)
                    {
                        AiKnowledgeMetrics.RetrievalUnavailableCount.Add(1);
                        throw new ServiceException("retrieval_unavailable", "知识检索服务暂不可用", 503);
                    }
                }
            }
        }

        var keywordLimit = Math.Clamp(ragOptions.Value.HybridSearchCandidateLimit, 1, 100);
        async Task<IReadOnlyList<AiVectorMatch>> RecallKeywordsAsync(int limit, string channelPrefix = "")
        {
            if (!ragOptions.Value.HybridSearchEnabled)
            {
                return [];
            }
            return await RecallByKeywordAsync(visibleKnowledgeIds, request.Question, trace, timeout.Token,
                allowedDocumentIds, limit, channelPrefix);
        }

        await SearchVectorsAsync(request.Config.Threshold, topK, rankings);
        if (ragOptions.Value.HybridSearchEnabled)
        {
            var keywordRanking = await RecallKeywordsAsync(keywordLimit);
            if (keywordRanking.Count > 0)
            {
                AiKnowledgeMetrics.KeywordRecallCount.Add(keywordRanking.Count);
                rankings.Add(keywordRanking);
            }
        }
        else
        {
            trace?.AddChannel(RetrievalTraceCollector.KeywordChannel, 0, "混合检索未启用");
        }

        // 空结果降级：首轮融合为空时放宽阈值与候选数再召回一次；二次仍空保持 Empty，不伪造命中。
        if (rankings.Sum(a => a.Count) == 0 && ragOptions.Value.EmptyRetryEnabled)
        {
            var retryThreshold = Math.Max(0d,
                request.Config.Threshold * Math.Clamp(ragOptions.Value.EmptyRetryThresholdFactor, 0d, 1d));
            var retryTopK = Math.Clamp(topK * Math.Clamp(ragOptions.Value.EmptyRetryTopKFactor, 1, 5), 1, 100);
            var retryKeywordLimit = Math.Clamp(keywordLimit * Math.Clamp(ragOptions.Value.EmptyRetryTopKFactor, 1, 5),
                1, 100);
            // 三个参数都没放宽时重试只会重跑同一批查询，必然仍为空；直接跳过，不白跑一轮向量检索。
            if (retryThreshold < request.Config.Threshold || retryTopK > topK || retryKeywordLimit > keywordLimit)
            {
                await SearchVectorsAsync(retryThreshold, retryTopK, rankings, RetryChannelPrefix);
                if (ragOptions.Value.HybridSearchEnabled)
                {
                    var keywordRanking = await RecallKeywordsAsync(retryKeywordLimit, RetryChannelPrefix);
                    if (keywordRanking.Count > 0)
                    {
                        AiKnowledgeMetrics.KeywordRecallCount.Add(keywordRanking.Count);
                        rankings.Add(keywordRanking);
                    }
                }
                var recovered = rankings.Sum(a => a.Count);
                trace?.AddStage("degraded_retry", 0, recovered,
                    $"阈值 {request.Config.Threshold:0.##}→{retryThreshold:0.##}，TopK {topK}→{retryTopK}");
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
            : Math.Clamp(Math.Max(topK, ragOptions.Value.RerankCandidateLimit), 1, 100);
        var best = AiVectorRrf.Fuse(rankings, candidateLimit).ToArray();
        AiKnowledgeMetrics.FusedCount.Add(best.Length);
        trace?.AddStage("rrf", rankings.Sum(a => a.Count), best.Length);
        if (best.Length == 0)
        {
            return Empty();
        }
        var rows = await repository.ListReadyCitationRowsAsync(best.Select(a => a.ChunkId).ToArray(), timeout.Token);
        if (rows.Count == 0)
        {
            return Empty();
        }
        var rowMap = rows.ToDictionary(a => a.ChunkId);
        var candidates = best.Where(a => rowMap.ContainsKey(a.ChunkId)).Select(a => (Match: a, Row: rowMap[a.ChunkId]))
            .ToArray();
        if (candidates.Length == 0)
        {
            return Empty();
        }
        var ordered = (string.IsNullOrEmpty(rerankKey)
            ? candidates.Take(topK).Select(a => (a.Row, Score: a.Match.Score))
            : await RerankAsync(rerankKey, request.Question, candidates, topK, trace, timeout.Token, ct)).ToList();
        trace?.AddStage("rerank", candidates.Length, ordered.Count, rerankSkipNote);

        ordered = await ApplyPostRetrievalAsync(ordered,
            queryVectors.Count == 1 ? queryVectors.Values.First() : null, trace, timeout.Token);
        if (ordered.Count == 0)
        {
            return Empty();
        }

        var budget = Math.Clamp(request.MaxContextChars, 500, 200_000);
        var context = new StringBuilder("<knowledge_context>");
        var citations = new List<AiChatCitation>();
        // 父子分块下同一父块的多个子块可能同时命中；父块正文只喂一次，避免上下文重复膨胀。
        var fedParents = new HashSet<(long DocumentId, string ParentContent)>();
        var citationNo = 0;
        var contextTokens = 0L;
        foreach (var (row, score) in ordered)
        {
            // 父子分块：命中子块时以父块正文喂上下文（小块召回、大块喂养），引用仍指向子块。
            var feed = string.IsNullOrEmpty(row.ParentContent) ? row.Content : row.ParentContent!;
            if (!string.IsNullOrEmpty(row.ParentContent)
                && !fedParents.Add((row.DocumentId, row.ParentContent)))
            {
                continue;
            }
            var prefix = $"[引用{++citationNo}] 知识库：{row.KnowledgeName}；文件：{row.FileName}\n";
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
            citations.Add(new AiChatCitation(row.KnowledgeId, row.KnowledgeName, row.DocumentId,
                row.FileName, row.ChunkId, row.ChunkNo, snippet, score, row.DocumentCode));
        }
        // 上下文装配阶段的候选流失（字符预算裁剪 + 同父块只喂一次）同样要能被排障看到。
        trace?.AddStage("context", ordered.Count, citations.Count,
            citations.Count < ordered.Count ? "字符预算裁剪或同父块去重" : null);
        if (citations.Count > 0)
        {
            context.Append("</knowledge_context>");
            AiKnowledgeMetrics.ContextTokens.Record(contextTokens);
        }
        return citations.Count == 0
            ? Empty()
            : new AiKnowledgeRetrievalResult([new AiChatHistoryMessage("system", context.ToString())], citations);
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
            var limit = Math.Clamp(limitOverride ?? ragOptions.Value.HybridSearchCandidateLimit, 1, 100);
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
    /// Rerank 重排：送排前先做体积收敛（单条截断 + 总量预算），送排候选按重排分数降序；
    /// 未送排或模型未返回的候选保留融合分数排在其后，不直接丢弃；
    /// 模型缺失、类型不符或调用失败时整体降级为融合原顺序。
    /// </summary>
    private async Task<(AiKnowledgeCitationRow Row, double Score)[]> RerankAsync(string modelKey, string question,
        (AiVectorMatch Match, AiKnowledgeCitationRow Row)[] candidates, int topK,
        RetrievalTraceCollector? trace, CancellationToken timeoutToken, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var (inputs, indexes, trimmed) = AiRerankInputBudget.Build(
                candidates.Select(a => a.Row.Content).ToArray(),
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
                return candidates.Take(topK).Select(a => (a.Row, a.Match.Score)).ToArray();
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
                return candidates.Take(topK).Select(a => (a.Row, a.Match.Score)).ToArray();
            }

            return candidates
                .Select((item, index) => (item, index))
                .OrderByDescending(pair => scores.ContainsKey(pair.index))
                .ThenByDescending(pair => scores.GetValueOrDefault(pair.index, double.NegativeInfinity))
                .ThenByDescending(pair => pair.item.Match.Score)
                .ThenBy(pair => pair.item.Row.ChunkId)
                .Take(topK)
                .Select(pair => (pair.item.Row,
                    scores.TryGetValue(pair.index, out var score) ? Math.Max(score, 0d) : pair.item.Match.Score))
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
            return candidates.Take(topK).Select(a => (a.Row, a.Match.Score)).ToArray();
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "关键词召回失败，已退化为纯向量检索")]
        public static partial void LogKeywordRecallFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Rerank 模型 {ModelKey} 重排失败，已退化为融合原顺序")]
        public static partial void LogRerankFallback(ILogger logger, string? modelKey, Exception exception);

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
