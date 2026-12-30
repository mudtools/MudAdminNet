using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;

/// <summary>
/// 结构树导航读取：把编译产物切成「本层 + 限定深度的子树」，并给出继续下钻的 <c>nextPath</c>。
/// 未编译（无状态行或无产物）统一返回 <c>not_compiled</c>，工具侧据此回退向量检索。
/// <para>
/// 可见性口径与原文读取、图谱工具一致：先按当轮绑定集合与 ReadBit 裁决库，再确认文档归属且已就绪；
/// 越权与不存在同文案返回，避免把库/文档存在性变成探测信号。
/// </para>
/// </summary>
public sealed class KnowledgeStructureReader(
    IAiKnowledgeCompileStore compileStore,
    IAiKnowledgeCompileArtifactReader artifactReader,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    IAiKnowledgeRetrievalReadStore retrievalReadStore,
    IOptions<AiRagOptions> ragOptions)
    : IKnowledgeStructureReader
{
    /// <summary>缺省下钻层数（未传 depth 时）。</summary>
    public const int DefaultDepth = 1;

    /// <summary>越权或不可见状态（与不存在同文案，仅工具侧指标区分）。</summary>
    public const string StatusForbidden = "forbidden";

    public async Task<KnowledgeStructureSlice> ReadAsync(KnowledgeStructureQuery query,
        CancellationToken ct = default)
    {
        var (knowledgeId, documentId) = await ResolveTargetsAsync(query, ct);
        if (knowledgeId is null || documentId is null)
        {
            return NotCompiled("缺少知识库或文档定位");
        }

        // 结构导航同样受当轮绑定集合约束：仅给 documentId 时读取端会按文档归属解析出库，
        // 必须再确认该库在智能体绑定范围内，否则等于绕过绑定范围按文档直读。
        if (query.AllowedKnowledgeIds is { Count: > 0 }
            && !query.AllowedKnowledgeIds.Contains(knowledgeId.Value))
        {
            return Forbidden();
        }

        var knowledge = await knowledgeStore.GetAsync(knowledgeId.Value, ct);
        if (knowledge is null || knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            return NotCompiled("知识库不可用");
        }

        if (!await accessGuard.CanAccessAsync(knowledgeId.Value, AiKnowledgeResourceAccess.ReadBit, ct))
        {
            return Forbidden();
        }

        // 旧代次产物不得参与导航：代次不一致说明索引已刷新，编译结果可能引用失效分段，统一走 not_compiled 文本回退。
        var document = await documentStore.GetDocumentAsync(documentId.Value, ct);
        var state = await compileStore.LoadStateAsync(knowledgeId.Value, documentId.Value, ct);
        if (document is null || state?.Status != AiKnowledgeCompileStatus.Ready
            || state.ArtifactIndexGeneration != document.IndexGeneration)
        {
            return NotCompiled("编译产物已过期或尚未生成，等待重新编译");
        }

        var tree = await artifactReader.LoadTreeAsync(knowledgeId.Value, documentId.Value, ct);
        if (tree.Count == 0)
        {
            return NotCompiled("该文档尚未编译结构树");
        }

        var options = ragOptions.Value.Navigate;
        var depth = query.Depth <= 0 ? DefaultDepth : Math.Min(query.Depth, Math.Max(1, options.MaxDepth));
        var maxNodes = Math.Max(1, options.MaxNodesPerCall);

        var roots = tree.Where(node => node.ParentId is null).OrderBy(node => node.OrderNo).ToList();
        if (roots.Count == 0)
        {
            return NotCompiled("结构树缺少根节点");
        }

        var startPath = string.IsNullOrWhiteSpace(query.Path) ? roots[0].Path : query.Path;
        var startNode = tree.FirstOrDefault(node => string.Equals(node.Path, startPath, StringComparison.Ordinal))
                        ?? roots[0];
        var startLevel = startNode.Level;

        var descendants = tree.Where(node => IsAtOrUnder(node, startNode)).ToList();
        var withinDepth = descendants
            .Where(node => node.Level <= startLevel + depth)
            .OrderBy(node => node.Level)
            .ThenBy(node => node.OrderNo)
            .ToList();

        var limit = Math.Min(maxNodes, withinDepth.Count);
        var page = withinDepth.GetRange(0, limit);
        var hasMore = limit < withinDepth.Count
                      || descendants.Exists(node => node.Level > startLevel + depth);
        var nextPath = hasMore
            ? withinDepth.Skip(limit).FirstOrDefault() is { } extra ? extra.Path
                : descendants.FirstOrDefault(node => node.Level > startLevel + depth)?.Path
            : null;

        var meta = await LoadChunkMetaAsync(page, ct).ConfigureAwait(false);

        return new KnowledgeStructureSlice(true, AiKnowledgeCompileStatus.Ready, null,
            page.Select(node => new KnowledgeStructureNode(node.Id, node.ParentId, node.NodeType, node.Title,
                node.Level, node.OrderNo, node.Path, node.PageNo, node.GetChunkRefs(), node.Summary,
                MetaFor(node, meta))).ToArray(),
            nextPath, knowledgeId.Value, documentId.Value);
    }

    /// <summary>
    /// 按本批节点的分段主键回表已就绪分段，补齐分段号/文件名/标题位；
    /// 未就绪或不可见的分段不回表，工具侧按缺失退化为节点标题，保持引用可定位。
    /// </summary>
    private async Task<IReadOnlyDictionary<long, KnowledgeStructureChunkMeta>> LoadChunkMetaAsync(
        List<AiKnowledgeStructureNode> page, CancellationToken ct)
    {
        var ids = page.SelectMany(node => node.GetChunkRefs()).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, KnowledgeStructureChunkMeta>();
        }

        var rows = await retrievalReadStore.ListReadyCitationRowsAsync(ids, ct).ConfigureAwait(false);
        if (rows is not { Count: > 0 })
        {
            return new Dictionary<long, KnowledgeStructureChunkMeta>();
        }

        return rows.GroupBy(row => row.ChunkId)
            .ToDictionary(group => group.Key,
                group => new KnowledgeStructureChunkMeta(group.Key, group.First().ChunkNo,
                    group.First().FileName, group.First().Heading));
    }

    private static IReadOnlyList<KnowledgeStructureChunkMeta> MetaFor(AiKnowledgeStructureNode node,
        IReadOnlyDictionary<long, KnowledgeStructureChunkMeta> meta)
        => [.. node.GetChunkRefs().Where(meta.ContainsKey).Select(id => meta[id])];

    private static bool IsAtOrUnder(AiKnowledgeStructureNode node, AiKnowledgeStructureNode root)
    {
        if (node.Id == root.Id)
        {
            return true;
        }
        return node.Path.StartsWith(root.Path + ".", StringComparison.Ordinal);
    }

    private static KnowledgeStructureSlice NotCompiled(string message)
        => new(false, "not_compiled", message, [], null);

    private static KnowledgeStructureSlice Forbidden()
        => new(false, StatusForbidden, "缺少知识库或文档定位", [], null);

    private async Task<(long? KnowledgeId, long? DocumentId)> ResolveTargetsAsync(KnowledgeStructureQuery query,
        CancellationToken ct)
    {
        if (query.DocumentId is { } documentId)
        {
            var document = await documentStore.GetDocumentAsync(documentId, ct);
            // 显式库与文档必须同属一包：不静默换库加载，错配与不存在同口径返回。
            if (document is null || document.Status != AiKnowledgeDocumentStatus.Ready
                || (query.KnowledgeId is { } explicitKnowledgeId
                    && document.KnowledgeId != explicitKnowledgeId))
            {
                return (null, null);
            }

            return (document.KnowledgeId, documentId);
        }

        if (query.KnowledgeId is { } knowledgeId)
        {
            var documentIds = await compileStore.ListReadyDocumentIdsAsync(knowledgeId, ct);
            return (knowledgeId, documentIds.Count == 0 ? null : documentIds[0]);
        }

        return (null, null);
    }
}
