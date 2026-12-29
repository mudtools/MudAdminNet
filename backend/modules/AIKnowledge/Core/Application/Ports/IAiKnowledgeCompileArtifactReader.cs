using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>
/// 编译产物只读查询端口：结构树 / 页索引 / Wiki 三类派生产物；
/// 未编译或未就绪一律返回空集合，由调用方结合状态行决定展示口径。
/// </summary>
public interface IAiKnowledgeCompileArtifactReader
{
    /// <summary>读取整棵结构树（按层级与顺序）；未就绪返回空集合。</summary>
    Task<IReadOnlyList<AiKnowledgeStructureNode>> LoadTreeAsync(long knowledgeId, long documentId,
        CancellationToken ct = default);

    /// <summary>读取页面索引行（按页码升序）；未就绪返回空集合。</summary>
    Task<IReadOnlyList<AiKnowledgePageIndex>> LoadPagesAsync(long knowledgeId, long documentId,
        CancellationToken ct = default);

    /// <summary>读取 Wiki 摘要行（按主键升序）；未就绪返回空集合。</summary>
    Task<IReadOnlyList<AiKnowledgeWiki>> LoadWikiAsync(long knowledgeId, long documentId,
        CancellationToken ct = default);
}
