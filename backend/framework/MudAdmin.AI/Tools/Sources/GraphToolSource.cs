using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// 知识结构/图谱导航工具来源（Agentic 模式）：<c>navigate_tree</c> / <c>graph_explore</c> /
/// <c>traverse_ontology</c>。命中片段统一写入本轮 <see cref="AiRetrievalLedger"/> 并分配稳定编号，脱敏在源内完成。
/// </summary>
internal sealed partial class GraphToolSource(
    IEnumerable<IKnowledgeStructureReader> structureReaders,
    IEnumerable<IKnowledgeGraphReader> graphReaders,
    IEnumerable<IAiKnowledgeClaimReader> claimReaders,
    IAiContentMasker contentMasker,
    IOptionsMonitor<AiOptions> options,
    ILogger<GraphToolSource> logger) : IAiToolSource
{
    private const int MaxNavClaims = 8;
    private const int MaxClaimQueryTake = 100;

    private readonly IKnowledgeStructureReader? _structureReader = structureReaders.FirstOrDefault();
    private readonly IKnowledgeGraphReader? _graphReader = graphReaders.FirstOrDefault();
    private readonly IAiKnowledgeClaimReader? _claimReader = claimReaders.FirstOrDefault();

    public string Key => "graph";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var config = context.Knowledge;
        var mode = AiRetrievalModes.Normalize(context.RetrievalMode ?? config?.RetrievalMode);
        var knowledgeIds = context.KnowledgeIds;
        // 生效（经全局硬上限钳制）的轮次预算：占位与真实挂载共用同一口径，
        // 避免描述文案仍写中等档名义轮次而与实际可用轮次漂移。
        // 预算判定已隐含 config 非空，复合条件仅为编译器流分析保留可空收窄
        var budget = IsAgenticEligible(mode, config, knowledgeIds) && config is not null
            ? AiAgenticBudget.Create(context.AgenticDepth ?? config.AgenticDepth, options.CurrentValue, logger)
            : null;

        if (context.TurnScope is null)
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>(Placeholders(
                    budget?.MaxRounds ?? Math.Max(1, options.CurrentValue.Rag.Agentic.DepthBudgets.Medium.MaxRounds))
                .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
                .ToList());
        }

        if (budget is null || knowledgeIds is not { Count: > 0 })
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>([]);
        }
        var descriptions = Descriptions(budget.MaxRounds);
        var navigateDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.NavigateTreeToolName,
            descriptions.navigateTree);
        var graphExploreDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.GraphExploreToolName,
            descriptions.graphExplore);
        var traverseOntologyDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.TraverseOntologyToolName,
            descriptions.traverseOntology);
        var methods = new RetrievalToolSupport.FunctionMethods(
            (_, _, _, _) => throw new NotSupportedException(),
            (_, _, _, _, _, _) => throw new NotSupportedException(),
            (_, _, _, _, _, _) => throw new NotSupportedException(),
            (_, _, _, _, _, _) => throw new NotSupportedException(),
            async (knowledgeId, documentId, path, depth, intent, callCt) =>
                await NavigateTreeAsync(context.TurnScope, budget, knowledgeIds, knowledgeId, documentId,
                    path, depth, intent, callCt),
            async (knowledgeId, entity, relationType, depth, intent, callCt) =>
                await GraphExploreAsync(context.TurnScope, budget, knowledgeIds, knowledgeId, entity,
                    relationType, depth, intent, callCt),
            async (knowledgeId, subject, predicate, objectValue, intent, callCt) =>
                await TraverseOntologyAsync(context.TurnScope, budget, knowledgeIds, knowledgeId, subject,
                    predicate, objectValue, intent, callCt));
        var items = new List<AiToolFunction>
        {
            new(navigateDescriptor, RetrievalToolSupport.CreateFunction(methods, "NavigateTree",
                AiToolCatalog.NavigateTreeToolName, descriptions.navigateTree)),
            new(graphExploreDescriptor, RetrievalToolSupport.CreateFunction(methods, "GraphExplore",
                AiToolCatalog.GraphExploreToolName, descriptions.graphExplore)),
            new(traverseOntologyDescriptor, RetrievalToolSupport.CreateFunction(methods, "TraverseOntology",
                AiToolCatalog.TraverseOntologyToolName, descriptions.traverseOntology))
        };
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items
            .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
            .ToList());
    }

    internal static (string navigateTree, string graphExplore, string traverseOntology) Descriptions(int maxRounds)
        => (
            "在已编译的知识文档结构树上逐层下钻导航：返回本层节点标题、层级、摘要、chunk 引用以及与 path/intent "
            + "词项匹配度最高的至多 8 条 Claim（带 ref=[ID:n]）。入参 knowledgeId?/documentId? 为字符串 ID，"
            + "path 指定起点，depth 最大 3，intent 可省略。未编译返回 not_compiled，请改用 search_knowledge。",
            "沿实体关系做有界遍历：从 entity 出发按 relationType 扩展 depth 跳邻接实体（最多 2 跳），返回节点、边与"
            + "证据分段（带 [ID:n]）。knowledgeId 为字符串（可省略取首个绑定库），intent 为可选检索目的。",
            "按主语-谓语-宾语三元组检索本体断言，predicate/object 可空表示通配；返回匹配断言及其证据分段"
            + "（带 [ID:n]）。knowledgeId 为字符串，intent 为可选检索目的。"
        );

    private async Task<string> NavigateTreeAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, string? knowledgeId, string? documentId, string? path, int? depth,
        string? intent, CancellationToken ct)
    {
        if (_structureReader is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "error");
            return Error("error", "知识结构导航服务当前不可用，请稍后重试");
        }

        long? effectiveKnowledgeId = null;
        if (!string.IsNullOrWhiteSpace(knowledgeId))
        {
            if (!RetrievalToolSupport.TryParsePositiveId(knowledgeId, out var parsedKnowledgeId))
            {
                return Error("invalid_argument", "knowledgeId 必须是正整数字符串");
            }

            if (!knowledgeIds.Contains(parsedKnowledgeId))
            {
                AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "forbidden");
                return Error("forbidden", "该知识库不在当前智能体的绑定范围内");
            }

            effectiveKnowledgeId = parsedKnowledgeId;
        }

        long? effectiveDocumentId = null;
        if (!string.IsNullOrWhiteSpace(documentId))
        {
            if (!RetrievalToolSupport.TryParsePositiveId(documentId, out var parsedDocumentId))
            {
                return Error("invalid_argument", "documentId 必须是正整数字符串");
            }

            effectiveDocumentId = parsedDocumentId;
        }

        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(intent, required: false, fallback: path);
        if (intentError is not null)
        {
            return intentError;
        }

        var normalizedPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        var callKey = $"navigate_tree|{intentValue}|{effectiveKnowledgeId}|{effectiveDocumentId}|"
            + $"{normalizedPath ?? "-"}|{depth}";
        if (!scope.Retrieval.TryBeginSameCall(callKey, budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一导航参数每轮调用已达上限。");
        }

        if (RetrievalToolSupport.CheckBudget(scope, budget) is { } budgetReject)
        {
            return budgetReject;
        }

        scope.Retrieval.MarkSearchStarted();
        var query = new KnowledgeStructureQuery(scope.UserId, effectiveKnowledgeId, effectiveDocumentId,
            normalizedPath, Math.Clamp(depth ?? 1, 1, RetrievalToolSupport.MaxNavigateDepth), knowledgeIds);
        var slice = await _structureReader.ReadAsync(query, ct);
        if (!slice.Compiled)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "not_compiled");
            return Serialize(new
            {
                status = "not_compiled",
                message = await MaskAsync(slice.Message, ct),
                hint = RetrievalToolSupport.HintPrefix
            });
        }

        var resolvedKnowledgeId = slice.ResolvedKnowledgeId ?? effectiveKnowledgeId;
        var resolvedDocumentId = slice.ResolvedDocumentId ?? effectiveDocumentId;
        var chunkNodeMeta = new Dictionary<long, (KnowledgeStructureNode Node, KnowledgeStructureChunkMeta? Meta)>();
        var nodes = new List<object>(slice.Nodes.Count);
        foreach (var node in slice.Nodes)
        {
            var title = await MaskAsync(node.Title, ct);
            var summary = await MaskAsync(node.Summary, ct);
            var evidence = new List<object>(node.ChunkRefs.Count);
            if (resolvedKnowledgeId is not null && resolvedDocumentId is not null)
            {
                var meta = (node.Chunks ?? []).ToDictionary(item => item.ChunkId);
                foreach (var chunkId in node.ChunkRefs)
                {
                    meta.TryGetValue(chunkId, out var chunkMeta);
                    chunkNodeMeta.TryAdd(chunkId, (node, chunkMeta));
                    var registered = scope.Retrieval.RegisterRead(chunkId, resolvedDocumentId.Value,
                        resolvedKnowledgeId.Value, knowledgeName: string.Empty,
                        chunkNo: chunkMeta?.ChunkNo ?? 0, fileName: chunkMeta?.FileName ?? string.Empty,
                        documentCode: null,
                        heading: string.IsNullOrEmpty(chunkMeta?.Heading) ? title : chunkMeta.Heading,
                        content: string.IsNullOrEmpty(summary) ? title : summary);
                    evidence.Add(new
                    {
                        n = registered.Entry.IdNumber,
                        chunkId = RetrievalToolSupport.IdString(chunkId),
                        seen = !registered.IsNewContent
                    });
                }
            }

            nodes.Add(new
            {
                nodeId = node.NodeId,
                parentNodeId = node.ParentId,
                nodeType = node.NodeType,
                title,
                level = node.Level,
                orderNo = node.OrderNo,
                path = node.Path,
                pageNo = node.PageNo,
                summary,
                chunkRefs = node.ChunkRefs.Select(RetrievalToolSupport.IdString).ToArray(),
                evidence
            });
        }

        var claims = await BuildNavClaimsAsync(scope.UserId, knowledgeIds, chunkNodeMeta,
            normalizedPath, intentValue, scope.Retrieval, ct);
        AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "ok");
        return Serialize(new
        {
            status = "ok",
            knowledgeId = resolvedKnowledgeId is { } rk ? RetrievalToolSupport.IdString(rk) : null,
            documentId = resolvedDocumentId is { } rd ? RetrievalToolSupport.IdString(rd) : null,
            path = normalizedPath,
            depth = query.Depth,
            claims,
            nodes,
            nextPath = slice.NextPath,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    private async Task<string> GraphExploreAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, string? knowledgeId, string? entity, string? relationType, int? depth,
        string? intent, CancellationToken ct)
    {
        if (_graphReader is null)
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.GraphExploreToolName, "error");
            return Error("error", "知识图谱服务当前不可用，请稍后重试");
        }

        var (effectiveKnowledgeId, reject) = RetrievalToolSupport.ResolveBoundKnowledge(knowledgeId, knowledgeIds);
        if (reject is not null || effectiveKnowledgeId is null)
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.GraphExploreToolName, "forbidden");
            return reject!;
        }

        var normalizedEntity = entity?.Trim();
        if (string.IsNullOrEmpty(normalizedEntity))
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.GraphExploreToolName, "blocked");
            return BlockedEnvelope("invalid_argument", "entity 不能为空");
        }

        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(intent, required: false,
            fallback: normalizedEntity);
        if (intentError is not null)
        {
            return intentError;
        }

        var configuredDepth = Math.Max(1, options.CurrentValue.Rag.Navigate.MaxDepth);
        var callKey = $"graph_explore|{intentValue}|{effectiveKnowledgeId.Value}|{normalizedEntity}|"
            + $"{relationType ?? "-"}|{depth}";
        if (!scope.Retrieval.TryBeginSameCall(callKey, budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.GraphExploreToolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一图谱遍历参数每轮调用已达上限。");
        }

        if (RetrievalToolSupport.CheckBudget(scope, budget) is { } budgetReject)
        {
            return budgetReject;
        }

        scope.Retrieval.MarkSearchStarted();
        var query = new KnowledgeGraphQuery(scope.UserId, effectiveKnowledgeId.Value, normalizedEntity,
            string.IsNullOrWhiteSpace(relationType) ? null : relationType.Trim(),
            Math.Clamp(depth ?? RetrievalToolSupport.DefaultGraphDepth, 1,
                Math.Min(configuredDepth, RetrievalToolSupport.MaxGraphDepth)));
        var result = await _graphReader.ExploreAsync(query, ct);
        if (!result.Compiled)
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.GraphExploreToolName, result.Status);
            return Serialize(new
            {
                status = result.Status,
                message = await MaskAsync(result.Message, ct),
                hint = RetrievalToolSupport.HintPrefix
            });
        }

        var entities = new List<object>(result.Entities.Count);
        foreach (var item in result.Entities)
        {
            entities.Add(new
            {
                entityId = item.EntityId,
                name = item.Name,
                type = item.Type,
                description = await MaskAsync(item.Description, ct),
                aliases = item.Aliases ?? []
            });
        }
        var edges = result.Edges
            .Select(edge => new
            {
                sourceEntityId = edge.SourceEntityId,
                targetEntityId = edge.TargetEntityId,
                relationType = edge.RelationType,
                weight = Math.Round(edge.Weight, 4)
            })
            .ToList();
        var evidence = new List<object>(result.Evidence.Count);
        foreach (var item in result.Evidence)
        {
            var registered = scope.Retrieval.RegisterRead(item.ChunkId, item.DocumentId, item.KnowledgeId,
                item.KnowledgeName, item.ChunkNo, await MaskAsync(item.FileName, ct), item.DocumentCode,
                await MaskAsync(item.Heading, ct), await MaskAsync(item.Snippet, ct));
            evidence.Add(new
            {
                n = registered.Entry.IdNumber,
                seen = !registered.IsNewContent,
                chunkId = RetrievalToolSupport.IdString(item.ChunkId),
                documentId = RetrievalToolSupport.IdString(item.DocumentId),
                chunkNo = item.ChunkNo,
                fileName = registered.Entry.FileName,
                heading = registered.Entry.Heading,
                snippet = registered.IsNewContent ? registered.Entry.Snippet : null
            });
        }

        AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.GraphExploreToolName, "ok");
        return Serialize(new
        {
            status = "ok",
            knowledgeId = RetrievalToolSupport.IdString(effectiveKnowledgeId.Value),
            entity = normalizedEntity,
            relationType = query.RelationType,
            depth = query.Depth,
            entities,
            edges,
            evidence,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    private async Task<string> TraverseOntologyAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, string? knowledgeId, string? subject, string? predicate,
        string? objectValue, string? intent, CancellationToken ct)
    {
        if (_graphReader is null)
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.TraverseOntologyToolName, "error");
            return Error("error", "知识本体服务当前不可用，请稍后重试");
        }

        var (effectiveKnowledgeId, reject) = RetrievalToolSupport.ResolveBoundKnowledge(knowledgeId, knowledgeIds);
        if (reject is not null || effectiveKnowledgeId is null)
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.TraverseOntologyToolName, "forbidden");
            return reject!;
        }

        var normalizedSubject = subject?.Trim();
        if (string.IsNullOrEmpty(normalizedSubject))
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.TraverseOntologyToolName, "blocked");
            return BlockedEnvelope("invalid_argument", "subject 不能为空");
        }

        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(intent, required: false,
            fallback: normalizedSubject);
        if (intentError is not null)
        {
            return intentError;
        }

        var callKey = $"traverse_ontology|{intentValue}|{effectiveKnowledgeId.Value}|{normalizedSubject}|"
            + $"{predicate ?? "-"}|{objectValue ?? "-"}";
        if (!scope.Retrieval.TryBeginSameCall(callKey, budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.TraverseOntologyToolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一体检索参数每轮调用已达上限。");
        }

        if (RetrievalToolSupport.CheckBudget(scope, budget) is { } budgetReject)
        {
            return budgetReject;
        }

        scope.Retrieval.MarkSearchStarted();
        var query = new KnowledgeOntologyQuery(scope.UserId, effectiveKnowledgeId.Value, normalizedSubject,
            string.IsNullOrWhiteSpace(predicate) ? null : predicate.Trim(),
            string.IsNullOrWhiteSpace(objectValue) ? null : objectValue.Trim());
        var result = await _graphReader.TraverseAsync(query, ct);
        if (!result.Compiled)
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.TraverseOntologyToolName, result.Status);
            return Serialize(new
            {
                status = result.Status,
                message = await MaskAsync(result.Message, ct),
                hint = RetrievalToolSupport.HintPrefix
            });
        }

        var assertions = new List<object>(result.Assertions.Count);
        foreach (var assertion in result.Assertions)
        {
            var evidence = new List<object>(assertion.Evidence.Count);
            foreach (var item in assertion.Evidence)
            {
                var registered = scope.Retrieval.RegisterRead(item.ChunkId, item.DocumentId, item.KnowledgeId,
                    item.KnowledgeName, item.ChunkNo, await MaskAsync(item.FileName, ct), item.DocumentCode,
                    await MaskAsync(item.Heading, ct), await MaskAsync(item.Snippet, ct));
                evidence.Add(new
                {
                    n = registered.Entry.IdNumber,
                    seen = !registered.IsNewContent,
                    chunkId = RetrievalToolSupport.IdString(item.ChunkId),
                    documentId = RetrievalToolSupport.IdString(item.DocumentId),
                    chunkNo = item.ChunkNo,
                    fileName = registered.Entry.FileName,
                    heading = registered.Entry.Heading,
                    snippet = registered.IsNewContent ? registered.Entry.Snippet : null
                });
            }
            assertions.Add(new
            {
                subject = assertion.Subject,
                predicate = assertion.Predicate,
                objectValue = assertion.ObjectValue,
                evidence
            });
        }

        AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.TraverseOntologyToolName, "ok");
        return Serialize(new
        {
            status = "ok",
            knowledgeId = RetrievalToolSupport.IdString(effectiveKnowledgeId.Value),
            subject = normalizedSubject,
            predicate = query.Predicate,
            objectValue = query.ObjectValue,
            assertions,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    private async Task<List<object>> BuildNavClaimsAsync(long userId, IReadOnlyList<long> knowledgeIds,
        Dictionary<long, (KnowledgeStructureNode Node, KnowledgeStructureChunkMeta? Meta)> chunkNodeMeta,
        string? normalizedPath, string? intentValue, AiRetrievalLedger ledger, CancellationToken ct)
    {
        var result = new List<object>();
        if (_claimReader is null)
        {
            return result;
        }

        var chunkIds = chunkNodeMeta.Keys.Take(MaxClaimQueryTake).ToArray();
        if (chunkIds.Length == 0)
        {
            return result;
        }

        var terms = RetrievalToolSupport.ExtractTerms(normalizedPath, intentValue);
        if (terms.Count == 0)
        {
            return result;
        }

        try
        {
            var candidates = await _claimReader.ListByChunksAsync(new KnowledgeClaimQuery(userId, knowledgeIds, null,
                chunkIds, 60), ct);
            var ranked = candidates
                .Select(item => (Item: item, Overlap: RetrievalToolSupport.TermOverlap(terms, item.Statement)))
                .Where(pair => pair.Overlap > 0)
                .OrderByDescending(pair => pair.Overlap)
                .ThenBy(pair => pair.Item.ChunkNo)
                .Take(MaxNavClaims)
                .ToList();
            if (ranked.Count == 0)
            {
                return result;
            }

            var registeredIds = new Dictionary<long, int>();
            foreach (var pair in ranked)
            {
                var claim = pair.Item;
                if (!registeredIds.TryGetValue(claim.ChunkId, out var idNumber))
                {
                    chunkNodeMeta.TryGetValue(claim.ChunkId, out var context);
                    var meta = context.Meta;
                    var nodeSummary = context.Node is null ? null : context.Node.Summary;
                    var body = !string.IsNullOrWhiteSpace(nodeSummary) ? nodeSummary! : claim.Statement;
                    var registered = ledger.RegisterRead(claim.ChunkId, claim.DocumentId, claim.KnowledgeId,
                        string.Empty, meta?.ChunkNo ?? claim.ChunkNo,
                        meta?.FileName ?? claim.FileName, null, meta?.Heading, body);
                    idNumber = registered.Entry.IdNumber;
                    registeredIds[claim.ChunkId] = idNumber;
                }

                var statement = await MaskAsync(claim.Statement, ct);
                var quote = string.Equals(claim.QuoteStatus, AiKnowledgeClaimQuoteStatus.Exact, StringComparison.Ordinal)
                    ? await MaskAsync(claim.Quote, ct)
                    : null;
                result.Add(RetrievalToolSupport.ClaimView(statement, quote, claim.QuoteStatus, idNumber, claim.ChunkId));
            }

            if (result.Count > 0)
            {
                AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.NavigateTreeToolName, "claimed");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogNavClaimsFailed(logger, ex);
            return [];
        }

        return result;
    }

    /// <summary>
    /// Agentic 挂载判定：有效检索模式为 agentic、部署总闸开启、智能体绑定库非空且允许召回。
    /// 占位路径与真实构建共用，保证两条路径的轮次预算口径一致。
    /// </summary>
    private bool IsAgenticEligible(string mode, AiAgentKnowledgeConfig? config, IReadOnlyList<long>? knowledgeIds)
        => string.Equals(mode, AiRetrievalModes.Agentic, StringComparison.Ordinal)
           && options.CurrentValue.Rag.AgenticRetrievalEnabled
           && config is not null
           && config.RecallEnabled
           && knowledgeIds is { Count: > 0 };

    private static IReadOnlyList<AiToolFunction> Placeholders(int maxRounds)
    {
        var descriptions = Descriptions(maxRounds);
        return
        [
            new(AiToolDescriptors.Retrieval(AiToolCatalog.NavigateTreeToolName, descriptions.navigateTree),
                AIFunctionFactory.Create((Func<Task<string>>)(() => Task.FromResult(string.Empty)),
                    AiToolCatalog.NavigateTreeToolName, descriptions.navigateTree)),
            new(AiToolDescriptors.Retrieval(AiToolCatalog.GraphExploreToolName, descriptions.graphExplore),
                AIFunctionFactory.Create((Func<Task<string>>)(() => Task.FromResult(string.Empty)),
                    AiToolCatalog.GraphExploreToolName, descriptions.graphExplore)),
            new(AiToolDescriptors.Retrieval(AiToolCatalog.TraverseOntologyToolName, descriptions.traverseOntology),
                AIFunctionFactory.Create((Func<Task<string>>)(() => Task.FromResult(string.Empty)),
                    AiToolCatalog.TraverseOntologyToolName, descriptions.traverseOntology))
        ];
    }

    private static string BlockedEnvelope(string status, string message)
        => RetrievalToolSupport.BlockedEnvelope(status, message);

    private static string Error(string status, string message) => RetrievalToolSupport.Error(status, message);

    private static string Serialize(object value) => RetrievalToolSupport.Serialize(value);

    private Task<string> MaskAsync(string? value, CancellationToken ct)
        => RetrievalToolSupport.MaskAsync(contentMasker, value, ct);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "导航附加匹配 Claim 失败，仅返回结构大纲")]
        public static partial void LogNavClaimsFailed(ILogger logger, Exception exception);
    }
}
