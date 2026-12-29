using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>切块管线版本持久化端口：设置端写入与索引端读取共用。</summary>
public interface IAiKnowledgeChunkPipelineStore
{
    /// <summary>读取库级生效绑定（<see cref="AiKnowledgeBase.ActivePipelineVersionId"/> 指向的版本）。</summary>
    Task<AiKnowledgeChunkPipeline?> GetActiveAsync(long knowledgeId, CancellationToken ct = default);

    /// <summary>按主键读取管线版本（仅启用态可见）。</summary>
    Task<AiKnowledgeChunkPipeline?> GetAsync(long pipelineVersionId, CancellationToken ct = default);

    /// <summary>列出库内全部管线版本（按版本号升序），供管理端选择绑定。</summary>
    Task<IReadOnlyList<AiKnowledgeChunkPipeline>> ListAsync(long knowledgeId, CancellationToken ct = default);

    /// <summary>批量读取多个库的启用绑定行；未绑定的库不出现在结果中。</summary>
    Task<IReadOnlyList<AiKnowledgeChunkPipeline>> ListActiveAsync(IReadOnlyList<long> knowledgeIds,
        CancellationToken ct = default);

    /// <summary>取库内下一个管线版本号（当前最大值 + 1，无版本时返回 1）。</summary>
    Task<int> NextVersionAsync(long knowledgeId, CancellationToken ct = default);

    /// <summary>新增管线版本；同库版本号唯一索引兜底并发重复提交。</summary>
    Task AddAsync(AiKnowledgeChunkPipeline entity, CancellationToken ct = default);

    /// <summary>删除本库指定管线版本行（硬删）；行不存在或属于其它库时返回 false。</summary>
    Task<bool> DeleteAsync(long knowledgeId, long pipelineVersionId, CancellationToken ct = default);
}
