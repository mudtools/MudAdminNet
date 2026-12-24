using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// 结构树构建：按分段自带的标题层级还原「根—章—节—小节—段落」树，并把正文分段挂到最近的标题节点。
/// <list type="number">
/// <item>有标题层级：层级 1 → <c>section</c>，2 → <c>subsection</c>，≥3 → <c>paragraph</c>；同级按出现顺序编号。</item>
/// <item>无标题层级（纯文本/无版面结构）：整篇退化为单层根节点，全部 <c>chunk_refs</c> 挂在根上。</item>
/// <item>层级回退（如 1 之后直接 3）：按当前栈顶为父，不臆造中间层，避免路径与原文结构不一致。</item>
/// </list>
/// 节点主键由 <see cref="IIdGenerator"/> 预分配，使 Wiki 章节行可直接引用节点 ID。
/// </summary>
public sealed class StructureTreeBuilder(IIdGenerator ids)
{
    /// <summary>单文档节点上限的默认值（超出后不再新建标题节点，正文仍挂到当前节点，内容不丢）。</summary>
    public const int DefaultMaxNodes = 200;

    public IReadOnlyList<AiKnowledgeStructureNode> Build(long knowledgeId, long documentId,
        string documentTitle, IReadOnlyList<AiKnowledgeCompileChunkView> chunks, int maxNodes = DefaultMaxNodes)
    {
        var nodes = new List<AiKnowledgeStructureNode>();
        var refs = new List<List<long>>();
        var childCounts = new Dictionary<long, int>();

        var rootPage = chunks.FirstOrDefault(chunk => chunk.Page is not null)?.Page;
        var root = AppendNode(nodes, refs, childCounts, knowledgeId, documentId, parentId: null,
            AiKnowledgeStructureNode.TypeRoot, string.IsNullOrWhiteSpace(documentTitle) ? "未命名文档" : documentTitle,
            level: 0, path: "1", pageNo: rootPage, maxNodes);

        if (root is null)
        {
            return nodes;
        }

        // 栈顶即“当前标题节点”；层级严格小于新层级时才成为父节点。
        var stack = new List<(AiKnowledgeStructureNode Node, int Level)> { (root, Level: 0) };
        foreach (var chunk in chunks)
        {
            if (chunk.HeadingLevel is { } level && level > 0 && !string.IsNullOrWhiteSpace(chunk.Heading))
            {
                while (stack.Count > 1 && stack[^1].Level >= level)
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                var parent = stack[^1].Node;
                var orderNo = childCounts.GetValueOrDefault(parent.Id) + 1;
                var path = $"{parent.Path}.{orderNo}";
                var nodeType = level switch
                {
                    1 => AiKnowledgeStructureNode.TypeSection,
                    2 => AiKnowledgeStructureNode.TypeSubsection,
                    _ => AiKnowledgeStructureNode.TypeParagraph
                };
                var node = AppendNode(nodes, refs, childCounts, knowledgeId, documentId, parent.Id,
                    nodeType, chunk.Heading!, level, path, chunk.Page, maxNodes);
                if (node is not null)
                {
                    childCounts[parent.Id] = orderNo;
                    stack.Add((node, level));
                    refs[^1].Add(chunk.ChunkId);
                    continue;
                }

                // 节点预算耗尽：该标题降级为正文，挂到当前最近节点（不丢内容、不建超预算树）。
            }

            refs[^1].Add(chunk.ChunkId);
        }

        for (var index = 0; index < nodes.Count; index++)
        {
            var chunkRefs = refs[index];
            nodes[index].SetChunkRefs(chunkRefs);
        }
        return nodes;
    }

    private AiKnowledgeStructureNode? AppendNode(List<AiKnowledgeStructureNode> nodes, List<List<long>> refs,
        Dictionary<long, int> childCounts, long knowledgeId, long documentId, long? parentId, string nodeType,
        string title, int level, string path, int? pageNo, int maxNodes)
    {
        if (nodes.Count >= Math.Max(1, maxNodes))
        {
            return null;
        }

        var orderNo = parentId is null ? 1 : childCounts.GetValueOrDefault(parentId.Value) + 1;
        var node = AiKnowledgeStructureNode.Create(knowledgeId, documentId, parentId, nodeType, title,
            level, orderNo, path, pageNo);
        node.Id = ids.NextId();
        nodes.Add(node);
        refs.Add([]);
        return node;
    }
}
