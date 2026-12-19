using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>向量目标：描述一个索引代次对应的外部向量集合配置。</summary>
public sealed class AiKnowledgeVectorTarget : AuditableEntity
{
    /// <summary>向量目标主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>索引代次。</summary>
    public int IndexGeneration { get; set; }

    /// <summary>同步尝试次数。</summary>
    public int Attempts { get; set; }

    /// <summary>向量库提供者标识。</summary>
    public string Provider { get; set; } = "";

    /// <summary>向量集合名。</summary>
    public string CollectionName { get; set; } = "";

    /// <summary>向量维度。</summary>
    public int Dimension { get; set; }

    /// <summary>Embedding 模型标识。</summary>
    public string EmbeddingModelKey { get; set; } = "";
}
