using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;

/// <summary>
/// 结构树导航读取：把编译产物切成「本层 + 限定深度的子树」，并给出继续下钻的 <c>nextPath</c>。
/// 未编译（无状态行或无产物）统一返回 <c>not_compiled</c>，工具侧据此回退向量检索。
/// </summary>
public sealed class KnowledgeStructureReader(
    IAiKnowledgeCompileStore compileStore,
    IAiKnowledgeDocumentStore documentStore,
    IOptions<AiRagOptions> ragOptions)
    : IKnowledgeStructureReader
{
    /// <summary>缺省下钻层数（未传 depth 时）。</summary>
    public const int DefaultDepth = 1;

    public async Task<KnowledgeStructureSlice> ReadAsync(KnowledgeStructureQuery query,
        CancellationToken ct = default)
    {
        var (knowledgeId, documentId) = await ResolveTargetsAsync(query, ct);
        if (knowledgeId is null || documentId is null)
        {
            return NotCompiled("缺少知识库或文档定位");
        }

        var tree = await compileStore.LoadTreeAsync(knowledgeId.Value, documentId.Value, ct);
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

        return new KnowledgeStructureSlice(true, AiKnowledgeCompileStatus.Ready, null,
            page.Select(node => new KnowledgeStructureNode(node.Id, node.ParentId, node.NodeType, node.Title,
                node.Level, node.OrderNo, node.Path, node.PageNo, node.GetChunkRefs(), node.Summary)).ToArray(),
            nextPath);
    }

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

    private async Task<(long? KnowledgeId, long? DocumentId)> ResolveTargetsAsync(KnowledgeStructureQuery query,
        CancellationToken ct)
    {
        if (query.DocumentId is { } documentId)
        {
            if (query.KnowledgeId is { } explicitKnowledgeId)
            {
                return (explicitKnowledgeId, documentId);
            }

            var document = await documentStore.GetDocumentAsync(documentId, ct);
            return (document?.KnowledgeId, document is null ? null : documentId);
        }

        if (query.KnowledgeId is { } knowledgeId)
        {
            var documentIds = await compileStore.ListReadyDocumentIdsAsync(knowledgeId, ct);
            return (knowledgeId, documentIds.Count == 0 ? null : documentIds[0]);
        }

        return (null, null);
    }
}
