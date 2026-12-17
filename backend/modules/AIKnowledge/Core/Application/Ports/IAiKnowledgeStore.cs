using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>知识库聚合的持久化端口：只负责库本身与其可见性读写。</summary>
public interface IAiKnowledgeStore
{
    Task<AiKnowledgeEntity?> GetAsync(long id, CancellationToken ct = default);
    Task<bool> ExistsByNameAsync(string name, long? excludeId, CancellationToken ct = default);
    Task AddAsync(AiKnowledgeEntity entity, CancellationToken ct = default);

    /// <summary>
    /// 更新知识库。<paramref name="requiresReindex"/> 为 true 时把库内全部文档重置为待索引并推进代次：
    /// 更换 Embedding 模型（既有语义）与修改分块数值覆盖都会让已有分段与向量失效，
    /// 不重建就会出现"新配置只对之后上传的文档生效"的半生效状态。
    /// </summary>
    Task<bool> UpdateAsync(AiKnowledgeEntity entity, bool requiresReindex, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>仅推进并发版本（不改其它字段），用于授权等需要串行化写入的路径；版本不匹配返回 false。</summary>
    Task<bool> TouchVersionAsync(long id, int expectedVersion, DateTime nowUtc, CancellationToken ct = default);

    Task<bool> DeleteAsync(AiKnowledgeEntity entity, CancellationToken ct = default);
}
