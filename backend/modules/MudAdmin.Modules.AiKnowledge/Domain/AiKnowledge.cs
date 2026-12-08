using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledge : ConcurrencyEntity, IAggregateRoot
{
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;
    public const int MaxModelKeyLength = 100;
    public const int MaxCodeLength = 64;

    public long Id { get; set; }

    /// <summary>业务编码（仅展示，由系统内置编号规则生成，创建后不可修改）。</summary>
    public string Code { get; set; } = "";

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

    /// <summary>
    /// 库级文档元数据 schema（JSON 字段数组）；<c>null</c> 表示未声明，索引期不抽取元数据。
    /// <para>规范化为紧凑字段数组后落库，解析口径见 <see cref="AiKnowledgeMetadataSchema"/>。</para>
    /// </summary>
    public string? MetadataSchemaJson { get; set; }

    /// <summary>库级分块预设（paper/laws/table/presentation/one）；<c>null</c> 表示沿用全局策略。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>库级重叠百分比（0–50）；非空时优先于固定的重叠字符数。</summary>
    public int? ChunkOverlapPercent { get; set; }

    /// <summary>库级问题生成开关；<c>null</c> 表示沿用全局 <c>Ai:Rag:AutoQuestions</c>。</summary>
    public bool? AutoQuestions { get; set; }

    public static AiKnowledge Create(string name, string? description, string embeddingModelKey, long ownerId,
        string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > MaxCodeLength)
        {
            throw new DomainException($"知识库编码不能为空且不能超过 {MaxCodeLength} 个字符");
        }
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
            Code = code.Trim(),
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

    /// <summary>
    /// 设置库级元数据 schema（<c>null</c> = 清除，索引期不再抽取元数据）。
    /// <para>返回值表示是否变化；变化意味着已有文档的元数据与新 schema 不一致，调用方应重建索引。</para>
    /// </summary>
    public bool ChangeMetadataSchema(string? metadataSchemaJson)
    {
        var normalized = AiKnowledgeMetadataSchema.Normalize(metadataSchemaJson);
        if (string.Equals(normalized, MetadataSchemaJson, StringComparison.Ordinal))
        {
            return false;
        }

        MetadataSchemaJson = normalized;
        return true;
    }

    /// <summary>设置库级分块预设；未知名称直接拒绝，<c>null</c>/空串表示回到全局策略。</summary>
    public bool ChangeChunkingPreset(string? preset)
    {
        var normalized = string.IsNullOrWhiteSpace(preset) ? null : preset.Trim().ToLowerInvariant();
        if (normalized is not null && !AiKnowledgeChunkingPresets.IsKnown(normalized))
        {
            throw new DomainException($"未知的分块预设：{preset}");
        }
        if (string.Equals(normalized, ChunkingPreset, StringComparison.Ordinal))
        {
            return false;
        }

        ChunkingPreset = normalized;
        return true;
    }

    /// <summary>设置库级重叠百分比（0–50）；<c>null</c> 表示沿用固定重叠字符数。</summary>
    public bool ChangeChunkOverlapPercent(int? percent)
    {
        if (percent is < 0 or > 50)
        {
            throw new DomainException("分块重叠百分比必须在 0–50 之间");
        }
        if (percent == ChunkOverlapPercent)
        {
            return false;
        }

        ChunkOverlapPercent = percent;
        return true;
    }

    /// <summary>设置库级问题生成开关；<c>null</c> 表示沿用全局开关。</summary>
    public bool ChangeAutoQuestions(bool? autoQuestions)
    {
        if (autoQuestions == AutoQuestions)
        {
            return false;
        }

        AutoQuestions = autoQuestions;
        return true;
    }

    public void Disable() => Status = AiKnowledgeStatus.Disabled;

    public void Enable() => Status = AiKnowledgeStatus.Enabled;
}
