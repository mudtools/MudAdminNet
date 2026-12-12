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

    /// <summary>库级分块预设（paper/laws/table/presentation/one/qa）；<c>null</c> 表示沿用全局策略。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>库级重叠百分比（0–50）；非空时优先于固定的重叠字符数。</summary>
    public int? ChunkOverlapPercent { get; set; }

    /// <summary>库级问题生成开关；<c>null</c> 表示沿用全局 <c>Ai:Rag:AutoQuestions</c>。</summary>
    public bool? AutoQuestions { get; set; }

    /// <summary>
    /// 库级默认解析档位；上传文档未显式指定时取此值。
    /// <para>
    /// 只影响此后新上传的文档与显式"重置为库默认"的重跑：已有文档的 <c>ocr_mode</c> 已随行持久化，
    /// 改库级默认不会触发整库重索引（重跑 OCR 的成本远高于让用户在文档级逐篇选择）。
    /// </para>
    /// </summary>
    public string DefaultOcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    /// <summary>
    /// 库级视觉模型标识（供 <see cref="AiKnowledgeOcrMode.Vision"/> 档使用）；<c>null</c> 表示取全局默认视觉模型。
    /// <para>与库级默认解析档位同口径：只影响此后的索引重跑，改模型不触发整库重建。</para>
    /// </summary>
    public string? VisualModelKey { get; set; }

    /// <summary>
    /// 库级父子分块开关；<c>null</c> 表示沿用全局 <c>Ai:Rag:ParentChildEnabled</c>。
    /// <para>开=物化隐藏父行并让子行共享父块键；变更改变分段结构，必须整库重建索引。</para>
    /// </summary>
    public bool? ParentChild { get; set; }

    /// <summary>
    /// 库级向量相似度权重（0~1）；<c>null</c> 表示沿用全局 <c>Ai:Rag:VectorSimilarityWeight</c>。
    /// <para>仅影响查询期加权融合，不进入索引 digest，也不触发重建。</para>
    /// </summary>
    public double? VectorSimilarityWeight { get; set; }

    /// <summary>
    /// 库级纯向量开关；<c>null</c> 表示沿用全局（关键词通道按 <c>HybridSearchEnabled</c> 决定）。
    /// <para>开启后该库不参与关键词通道，也不参与融合中的关键词分。</para>
    /// </summary>
    public bool? VectorOnly { get; set; }

    /// <summary>
    /// 库级 rank feature 开关（默认关闭）：开启后检索期按
    /// 「融合分 + 标签相似度 + 块重要度」重排候选。
    /// <para>纯查询期策略，不进入索引 digest，也不触发重建。</para>
    /// </summary>
    public bool RankFeatureEnabled { get; set; }

    /// <summary>
    /// 库级表格行粒度切块：每块保留的数据行数（BUG-02 / PRD-25 §4.2）。
    /// <para><c>null</c> 表示自动（沿用整表为一块）；仅 <c>table</c> 预设生效；变更改变分段结构，必须整库重建索引。</para>
    /// </summary>
    public int? TableRowsPerChunk { get; set; }

    /// <summary>
    /// 库级查询增强开关（PRD-25 §4.4）：开启后召回测试可选择启用多查询扩展。
    /// <para>纯查询期策略，不进入索引 digest，也不触发重建。</para>
    /// </summary>
    public bool QueryExpansionEnabled { get; set; }

    /// <summary>
    /// 库级查询扩展模型键；<c>null</c> 表示取全局默认文本模型。
    /// <para>不使用会话模型：预览链路无会话语义，只按本键或全局默认解析。</para>
    /// </summary>
    public string? QueryExpansionModelKey { get; set; }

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

    /// <summary>
    /// 设置库级父子分块开关；<c>null</c> 表示沿用全局 <c>Ai:Rag:ParentChildEnabled</c>。
    /// 返回是否变化：变化即改变分段结构，调用方必须整库重建索引。
    /// </summary>
    public bool ChangeParentChild(bool? parentChild)
    {
        if (parentChild == ParentChild)
        {
            return false;
        }

        ParentChild = parentChild;
        return true;
    }

    /// <summary>设置库级向量相似度权重（0~1）；<c>null</c> 表示沿用全局值。非法取值直接拒绝。</summary>
    public bool ChangeVectorSimilarityWeight(double? weight)
    {
        if (weight is < 0 or > 1)
        {
            throw new DomainException("向量相似度权重必须在 0~1 之间");
        }
        // 纯向量库没有关键词通道参与加权，权重只能是 1（或留空），否则融合分被无谓缩放。
        if (VectorOnly == true && weight is not null and not 1)
        {
            throw new DomainException("纯向量检索开启时向量相似度权重必须为 1 或留空");
        }
        if (weight == VectorSimilarityWeight)
        {
            return false;
        }

        VectorSimilarityWeight = weight;
        return true;
    }

    /// <summary>设置库级纯向量开关；<c>null</c> 表示沿用全局行为。</summary>
    public bool ChangeVectorOnly(bool? vectorOnly)
    {
        if (vectorOnly == true && VectorSimilarityWeight is not null and not 1)
        {
            throw new DomainException("纯向量检索开启时向量相似度权重必须为 1 或留空");
        }
        if (vectorOnly == VectorOnly)
        {
            return false;
        }

        VectorOnly = vectorOnly;
        return true;
    }

    /// <summary>设置库级 rank feature 开关；查询期策略，变更不触发重建。</summary>
    public bool ChangeRankFeature(bool enabled)
    {
        if (enabled == RankFeatureEnabled)
        {
            return false;
        }

        RankFeatureEnabled = enabled;
        return true;
    }

    /// <summary>
    /// 设置库级表格行粒度（每块数据行数）；<c>null</c> 或 0 均表示关闭（自动整表）。
    /// <para>合法区间 1–1000；变更改变分段结构，调用方必须据此触发整库重建索引。</para>
    /// </summary>
    public bool ChangeTableRowsPerChunk(int? rows)
    {
        // 合法区间 1–1000；0 与 null 同义（关闭，自动整表），负数与超上限直接拒绝。
        if (rows is < 0 or > 1000)
        {
            throw new DomainException("表格行粒度必须在 1~1000 之间（0 或留空表示关闭）");
        }

        var normalized = rows is > 0 ? rows : null;
        if (normalized == TableRowsPerChunk)
        {
            return false;
        }

        TableRowsPerChunk = normalized;
        return true;
    }

    /// <summary>
    /// 设置库级查询增强开关与扩展模型键；纯查询期策略，变更不触发重建。
    /// </summary>
    public bool ChangeQueryExpansion(bool enabled, string? modelKey)
    {
        var normalized = string.IsNullOrWhiteSpace(modelKey) ? null : modelKey.Trim();
        if (normalized is { Length: > MaxModelKeyLength })
        {
            throw new DomainException($"查询扩展模型标识不能超过 {MaxModelKeyLength} 个字符");
        }
        if (enabled == QueryExpansionEnabled && normalized == QueryExpansionModelKey)
        {
            return false;
        }

        QueryExpansionEnabled = enabled;
        QueryExpansionModelKey = normalized;
        return true;
    }

    /// <summary>设置库级默认解析档位；未知取值直接拒绝。返回是否变化（变化不触发整库重索引）。</summary>
    public bool ChangeDefaultOcrMode(string? mode)
    {
        if (mode is not null && !AiKnowledgeOcrMode.IsValid(mode))
        {
            throw new DomainException($"未知的解析档位：{mode}");
        }
        var normalized = AiKnowledgeOcrMode.Normalize(mode);
        if (string.Equals(normalized, DefaultOcrMode, StringComparison.Ordinal))
        {
            return false;
        }

        DefaultOcrMode = normalized;
        return true;
    }

    /// <summary>设置库级视觉模型（<c>null</c> = 清除，Vision 档回退到全局默认视觉模型）。不触发整库重建。</summary>
    public bool ChangeVisualModel(string? visualModelKey)
    {
        if (visualModelKey is { Length: > MaxModelKeyLength })
        {
            throw new DomainException($"视觉模型标识不能超过 {MaxModelKeyLength} 个字符");
        }
        var normalized = string.IsNullOrWhiteSpace(visualModelKey) ? null : visualModelKey.Trim();
        if (string.Equals(normalized, VisualModelKey, StringComparison.Ordinal))
        {
            return false;
        }

        VisualModelKey = normalized;
        return true;
    }

    public void Disable() => Status = AiKnowledgeStatus.Disabled;

    public void Enable() => Status = AiKnowledgeStatus.Enabled;
}
