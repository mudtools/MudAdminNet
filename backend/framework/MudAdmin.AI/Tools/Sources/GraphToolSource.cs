using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 知识结构/图谱导航工具来源（Agentic 模式）：<c>navigate_tree</c> / <c>graph_explore</c> /
/// <c>traverse_ontology</c>。
/// <para>
/// 与检索工具源同口径：仅在真实对话构建且有效检索模式为 agentic、部署总闸开启、智能体绑定库非空时产出；
/// 授权页口径返回占位描述符。命中片段统一写入本轮 <see cref="AiRetrievalLedger"/> 并分配稳定 [ID:n]，
/// 脱敏在源内完成；未编译/未启用按状态信封降级，不抛错、不计检索轮次。
/// </para>
/// <para>
/// 模块端口均为可选依赖（<see cref="IKnowledgeStructureReader"/> / <see cref="IKnowledgeGraphReader"/>）：
/// 核心组合/执行端未装配知识模块时服务仍可构建，缺失侧的调用按不可用错误信封降级。
/// </para>
/// </summary>
internal sealed partial class GraphToolSource(
    IEnumerable<IKnowledgeStructureReader> structureReaders,
    IEnumerable<IKnowledgeGraphReader> graphReaders,
    IAiContentMasker contentMasker,
    IOptionsMonitor<AiOptions> options,
    ILogger<GraphToolSource> logger) : IAiToolSource
{
    private readonly IKnowledgeStructureReader? _structureReader = structureReaders.FirstOrDefault();

    private readonly IKnowledgeGraphReader? _graphReader = graphReaders.FirstOrDefault();

    public string Key => "graph";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        // 授权页：无轮级作用域、无快照模式，恒定登记占位描述符，使 retrieval:* 可被角色授权
        if (context.TurnScope is null)
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>(Placeholders()
                .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
                .ToList());
        }

        var config = context.Knowledge;
        var mode = AiRetrievalModes.Normalize(context.RetrievalMode ?? config?.RetrievalMode);
        var knowledgeIds = context.KnowledgeIds;
        if (!string.Equals(mode, AiRetrievalModes.Agentic, StringComparison.Ordinal)
            || !options.CurrentValue.Rag.AgenticRetrievalEnabled
            || config is null
            || !config.RecallEnabled
            || knowledgeIds is not { Count: > 0 })
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>([]);
        }

        var budget = AiAgenticBudget.Create(context.AgenticDepth ?? config.AgenticDepth,
            options.CurrentValue, logger);
        var descriptions = Descriptions(budget.MaxRounds);
        var navigateDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.NavigateTreeToolName,
            descriptions.navigateTree);
        var graphExploreDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.GraphExploreToolName,
            descriptions.graphExplore);
        var traverseOntologyDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.TraverseOntologyToolName,
            descriptions.traverseOntology);
        var items = new List<AiToolFunction>
        {
            new(navigateDescriptor, AIFunctionFactory.Create(
                (Func<long?, long?, string?, int?, CancellationToken, Task<string>>)(async (knowledgeId,
                    documentId, path, depth, callCt) =>
                    await NavigateTreeAsync(context.TurnScope, budget, knowledgeIds, knowledgeId, documentId,
                        path, depth, callCt)),
                AiToolCatalog.NavigateTreeToolName, descriptions.navigateTree)),
            new(graphExploreDescriptor, AIFunctionFactory.Create(
                (Func<long?, string?, string?, int?, CancellationToken, Task<string>>)(async (knowledgeId,
                    entity, relationType, depth, callCt) =>
                    await GraphExploreAsync(context.TurnScope, budget, knowledgeIds, knowledgeId, entity,
                        relationType, depth, callCt)),
                AiToolCatalog.GraphExploreToolName, descriptions.graphExplore)),
            new(traverseOntologyDescriptor, AIFunctionFactory.Create(
                (Func<long?, string?, string?, string?, CancellationToken, Task<string>>)(async (knowledgeId,
                    subject, predicate, objectValue, callCt) =>
                    await TraverseOntologyAsync(context.TurnScope, budget, knowledgeIds, knowledgeId, subject,
                        predicate, objectValue, callCt)),
                AiToolCatalog.TraverseOntologyToolName, descriptions.traverseOntology))
        };
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items
            .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
            .ToList());
    }

    /// <summary>按预算生成三个导航工具的说明文案（深度/轮次上限对模型可见）。</summary>
    internal static (string navigateTree, string graphExplore, string traverseOntology) Descriptions(int maxRounds)
        => (
            "在已编译的知识文档结构树上逐层下钻导航：返回本层节点的标题、层级、页码、摘要与可精读的 "
            + "chunk 引用，并给出 nextPath 继续下钻；入参 knowledgeId?/documentId? 定位文档，path 指定起点，"
            + "depth 最大 3。该文档尚未编译时返回 not_compiled，请改用 search_knowledge。",
            "沿实体关系做有界遍历：从 entity 出发按 relationType 扩展 depth 跳邻接实体（最多 2 跳），返回节点、边与"
            + "证据分段（带 [ID:n]）。库未启用图谱返回 not_enabled，未编译返回 not_compiled；"
            + "同一实体的证据可继续用 read_chunk 精读。",
            "按主语-谓语-宾语三元组检索本体断言，predicate/object 可空表示通配；返回匹配断言及其证据分段"
            + "（带 [ID:n]）。库未启用本体检索返回 not_enabled，未编译返回 not_compiled。"
        );

    private async Task<string> NavigateTreeAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, long? knowledgeId, long? documentId, string? path, int? depth,
        CancellationToken ct)
    {
        if (_structureReader is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "error");
            return Error("error", "知识结构导航服务当前不可用，请稍后重试");
        }
        var effectiveKnowledgeId = knowledgeId is > 0 ? knowledgeId : null;
        if (effectiveKnowledgeId is not null && !knowledgeIds.Contains(effectiveKnowledgeId.Value))
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "forbidden");
            return Error("forbidden", "该知识库不在当前智能体的绑定范围内");
        }
        var effectiveDocumentId = documentId is > 0 ? documentId : null;
        var normalizedPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        var callKey = $"navigate|{effectiveKnowledgeId}|{effectiveDocumentId}|{normalizedPath ?? "-"}|{depth}";
        if (!scope.Retrieval.TryBeginSameCall(callKey, budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一导航参数每轮只需读取一次。");
        }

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
        var nodes = new List<object>(slice.Nodes.Count);
        foreach (var node in slice.Nodes)
        {
            var title = await MaskAsync(node.Title, ct);
            var summary = await MaskAsync(node.Summary, ct);
            // 命中片段同样进账本，分配稳定 [ID:n]；节点摘要缺失时退化为标题文本。
            var evidence = new List<object>(node.ChunkRefs.Count);
            if (resolvedKnowledgeId is not null && resolvedDocumentId is not null)
            {
                // 分段定位元数据由读取端回表补齐；缺失时退化为节点标题，引用仍可定位。
                var meta = (node.Chunks ?? []).ToDictionary(item => item.ChunkId);
                foreach (var chunkId in node.ChunkRefs)
                {
                    meta.TryGetValue(chunkId, out var chunkMeta);
                    var entry = scope.Retrieval.RegisterRead(chunkId, resolvedDocumentId.Value,
                        resolvedKnowledgeId.Value, knowledgeName: string.Empty,
                        chunkNo: chunkMeta?.ChunkNo ?? 0, fileName: chunkMeta?.FileName ?? string.Empty,
                        documentCode: null,
                        heading: string.IsNullOrEmpty(chunkMeta?.Heading) ? title : chunkMeta.Heading,
                        // 掩码把空摘要转成空串，必须按空串回退标题，否则证据正文与片段会丢失。
                        content: string.IsNullOrEmpty(summary) ? title : summary);
                    evidence.Add(new { n = entry.IdNumber, chunkId });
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
                chunkRefs = node.ChunkRefs,
                evidence
            });
        }
        AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.NavigateTreeToolName, "ok");
        return Serialize(new
        {
            status = "ok",
            knowledgeId = resolvedKnowledgeId,
            documentId = resolvedDocumentId,
            path = normalizedPath,
            depth = query.Depth,
            nodes,
            nextPath = slice.NextPath,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    /// <summary>
    /// 图谱邻接遍历：绑定范围校验后交给读取端做可见性收敛；not_enabled / not_compiled 原样透传，
    /// 证据片段登记进检索账本，与 read_chunk 的 [ID:n] 口径一致。
    /// </summary>
    private async Task<string> GraphExploreAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, long? knowledgeId, string? entity, string? relationType, int? depth,
        CancellationToken ct)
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

        var configuredDepth = Math.Max(1, options.CurrentValue.Rag.Navigate.MaxDepth);
        var callKey = $"graph_explore|{effectiveKnowledgeId.Value}|{normalizedEntity}|{relationType ?? "-"}|{depth}";
        if (!scope.Retrieval.TryBeginSameCall(callKey, budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.GraphExploreToolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一图谱遍历参数每轮只需调用一次。");
        }

        // 硬上限 2 跳：配置只允许收紧，不允许放宽到 2 跳以上。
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
            var entry = scope.Retrieval.RegisterRead(item.ChunkId, item.DocumentId, item.KnowledgeId,
                item.KnowledgeName, item.ChunkNo, await MaskAsync(item.FileName, ct), item.DocumentCode,
                await MaskAsync(item.Heading, ct), await MaskAsync(item.Snippet, ct));
            evidence.Add(new
            {
                n = entry.IdNumber,
                chunkId = item.ChunkId,
                documentId = item.DocumentId,
                chunkNo = item.ChunkNo,
                fileName = entry.FileName,
                heading = entry.Heading,
                snippet = entry.Snippet
            });
        }

        AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.GraphExploreToolName, "ok");
        return Serialize(new
        {
            status = "ok",
            knowledgeId = effectiveKnowledgeId.Value,
            entity = normalizedEntity,
            relationType = query.RelationType,
            depth = query.Depth,
            entities,
            edges,
            evidence,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    /// <summary>本体三元组检索：通配语义由读取端实现，工具层只做绑定范围与参数守卫。</summary>
    private async Task<string> TraverseOntologyAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, long? knowledgeId, string? subject, string? predicate,
        string? objectValue, CancellationToken ct)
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

        var callKey = $"traverse_ontology|{effectiveKnowledgeId.Value}|{normalizedSubject}|{predicate ?? "-"}"
            + $"|{objectValue ?? "-"}";
        if (!scope.Retrieval.TryBeginSameCall(callKey, budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnGraphExplore(AiToolCatalog.TraverseOntologyToolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一体检索参数每轮只需调用一次。");
        }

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
                var entry = scope.Retrieval.RegisterRead(item.ChunkId, item.DocumentId, item.KnowledgeId,
                    item.KnowledgeName, item.ChunkNo, await MaskAsync(item.FileName, ct), item.DocumentCode,
                    await MaskAsync(item.Heading, ct), await MaskAsync(item.Snippet, ct));
                evidence.Add(new
                {
                    n = entry.IdNumber,
                    chunkId = item.ChunkId,
                    documentId = item.DocumentId,
                    chunkNo = item.ChunkNo,
                    fileName = entry.FileName,
                    heading = entry.Heading,
                    snippet = entry.Snippet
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
            knowledgeId = effectiveKnowledgeId.Value,
            subject = normalizedSubject,
            predicate = query.Predicate,
            objectValue = query.ObjectValue,
            assertions,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    private IReadOnlyList<AiToolFunction> Placeholders()
    {
        var descriptions = Descriptions(Math.Max(1, options.CurrentValue.Rag.AgenticMaxRounds));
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
}
