using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledge : ConcurrencyEntity, IAggregateRoot
{
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;
    public const int MaxModelKeyLength = 100;

    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";

    /// <summary>
    /// 知识库级重排模型；<c>null</c> 表示库内问答与召回测试默认不启用重排。
    /// <para>
    /// 重排是查询期排序策略而不是索引属性：变更不触发重建索引、不影响 <see cref="AiKnowledgeVectorTarget"/>，
    /// 也不参与智能体检索（智能体只读取自身发布快照中的配置）。
    /// </para>
    /// </summary>
    public string? RerankModelKey { get; set; }

    public string Status { get; set; } = AiKnowledgeStatus.Enabled;
    public long OwnerId { get; set; }

    /// 知识库级分块目标字符数覆盖；<c>null</c> 表示沿用全局 <c>Ai:Rag:ChunkTargetChars</c>。</summary>
    public int? ChunkTargetChars { get; set; }

    /// 知识库级分块重叠字符数覆盖；<c>null</c> 表示沿用全局 <c>Ai:Rag:ChunkOverlapChars</c>。</summary>
    public int? ChunkOverlapChars { get; set; }

    public static AiKnowledge Create(string name, string? description, string embeddingModelKey, long ownerId)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
        {
            throw new DomainException($"知识库名称不能为空且不能超过 {MaxNameLength} 个字符");
        }
        if (description is { Length: > MaxDescriptionLength })
        {
            throw new DomainException($"知识库描述不能超过 {MaxDescriptionLength} 个字符");
        }
        if (string.IsNullOrWhiteSpace(embeddingModelKey) || embeddingModelKey.Trim().Length > MaxModelKeyLength)
        {
            throw new DomainException("请选择有效的 Embedding 模型");
        }
        return new AiKnowledge
        {
            Name = name.Trim(),
            Description = description,
            EmbeddingModelKey = embeddingModelKey.Trim(),
            OwnerId = ownerId,
            Version = 1
        };
    }

    public void UpdateDetails(string name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
        {
            throw new DomainException($"知识库名称不能为空且不能超过 {MaxNameLength} 个字符");
        }
        if (description is { Length: > MaxDescriptionLength })
        {
            throw new DomainException($"知识库描述不能超过 {MaxDescriptionLength} 个字符");
        }
        Name = name.Trim();
        Description = description;
    }

    public void ChangeEmbeddingModel(string embeddingModelKey)
    {
        if (string.IsNullOrWhiteSpace(embeddingModelKey) || embeddingModelKey.Trim().Length > MaxModelKeyLength)
        {
            throw new DomainException("请选择有效的 Embedding 模型");
        }
        EmbeddingModelKey = embeddingModelKey.Trim();
    }

    /// <summary>
    /// 设置库级重排模型（<c>null</c> = 清除，库内问答与召回测试默认不再启用重排）。
    /// <para>只影响查询期排序，不改变分段 / 向量目标，因此无需重建索引。</para>
    /// </summary>
    public void ChangeRerankModel(string? rerankModelKey)
    {
        if (rerankModelKey is { Length: > MaxModelKeyLength })
        {
            throw new DomainException($"重排模型标识不能超过 {MaxModelKeyLength} 个字符");
        }

        RerankModelKey = string.IsNullOrWhiteSpace(rerankModelKey) ? null : rerankModelKey.Trim();
    }

    /// <summary>
    /// 设置知识库级分块数值覆盖（<c>null</c> = 清除覆盖，回到全局值）。
    /// <para>
    /// 返回值表示是否发生变化：变化即意味着已有分段与新配置不再一致，调用方必须整库重建索引，
    /// 否则新配置只会对"之后新上传的文档"生效，形成难以察觉的半生效状态。
    /// </para>
    /// <para>取值域与配对校验见 <see cref="AiKnowledgeChunkSizing"/>（需要全局值，故由应用层在写入前调用）。</para>
    /// </summary>
    public bool ChangeChunkSizing(int? chunkTargetChars, int? chunkOverlapChars)
    {
        if (chunkTargetChars == ChunkTargetChars && chunkOverlapChars == ChunkOverlapChars)
        {
            return false;
        }

        ChunkTargetChars = chunkTargetChars;
        ChunkOverlapChars = chunkOverlapChars;
        return true;
    }

    public void Disable() => Status = AiKnowledgeStatus.Disabled;

    public void Enable() => Status = AiKnowledgeStatus.Enabled;
}
