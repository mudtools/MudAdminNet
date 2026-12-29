using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>知识库聚合：持有一组文档及其检索/分块等库级策略。</summary>
public sealed class AiKnowledgeBase : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>知识库名称最大长度。</summary>
    public const int MaxNameLength = 100;

    /// <summary>知识库描述最大长度。</summary>
    public const int MaxDescriptionLength = 500;

    /// <summary>模型标识最大长度。</summary>
    public const int MaxModelKeyLength = 100;

    /// <summary>业务编码最大长度。</summary>
    public const int MaxCodeLength = 64;

    /// <summary>知识库主键。</summary>
    public long Id { get; set; }

    /// <summary>业务编码（仅展示，由系统内置编号规则生成，创建后不可修改）。</summary>
    public string Code { get; set; } = "";

    /// <summary>知识库名称。</summary>
    public string Name { get; set; } = "";

    /// <summary>知识库描述。</summary>
    public string? Description { get; set; }

    /// <summary>Embedding 模型标识。</summary>
    public string EmbeddingModelKey { get; set; } = "";

    /// <summary>
    /// 知识库级重排模型；null=不启用重排。查询期策略：变更不重建索引、不影响向量目标，也不参与智能体检索。
    /// </summary>
    public string? RerankModelKey { get; set; }

    /// <summary>知识库状态（见 <see cref="AiKnowledgeStatus"/>）。</summary>
    public string Status { get; set; } = AiKnowledgeStatus.Enabled;

    /// <summary>知识库归属用户主键。</summary>
    public long OwnerId { get; set; }

    /// <summary>知识库级分块目标字符数覆盖；<c>null</c> 表示沿用全局 <c>Ai:Rag:ChunkTargetChars</c>。</summary>
    public int? ChunkTargetChars { get; set; }

    /// <summary>知识库级分块重叠字符数覆盖；<c>null</c> 表示沿用全局 <c>Ai:Rag:ChunkOverlapChars</c>。</summary>
    public int? ChunkOverlapChars { get; set; }

    /// <summary>库级文档元数据 schema（JSON）；null=未声明，索引期不抽取。解析口径见 AiKnowledgeMetadataSchema。</summary>
    public string? MetadataSchemaJson { get; set; }

    /// <summary>库级分块预设（paper/laws/table/presentation/one/qa）；<c>null</c> 表示沿用全局策略。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>库级重叠百分比（0–50）；非空时优先于固定的重叠字符数。</summary>
    public int? ChunkOverlapPercent { get; set; }

    /// <summary>库级问题生成开关；<c>null</c> 表示沿用全局 <c>Ai:Rag:AutoQuestions</c>。</summary>
    public bool? AutoQuestions { get; set; }

    /// <summary>库级默认解析档位：上传文档未显式指定时取此值；只影响此后新上传与“重置为库默认”的重跑，不触发整库重索引。</summary>
    public string DefaultOcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    /// <summary>库级视觉模型标识（Vision 档用）；null=取全局默认；改模型只影响此后重跑，不触发整库重建。</summary>
    public string? VisualModelKey { get; set; }

    /// <summary>库级父子分块开关；null=沿用全局；开启物化隐藏父行、子行共享父块键，变更必须整库重建索引。</summary>
    public bool? ParentChild { get; set; }

    /// <summary>库级向量相似度权重（0~1）；null=沿用全局；仅影响查询期融合，不进 digest、不触发重建。</summary>
    public double? VectorSimilarityWeight { get; set; }

    /// <summary>库级纯向量开关；null=沿用全局（关键词通道按 HybridSearchEnabled）；开启后不参与关键词通道与融合关键词分。</summary>
    public bool? VectorOnly { get; set; }

    /// <summary>库级 rank feature 开关（默认关闭）：检索期按「融合分 + 标签相似度 + 块重要度」重排候选；不进 digest、不触发重建。</summary>
    public bool RankFeatureEnabled { get; set; }

    /// <summary>库级表格行粒度（每块数据行数）；null=自动整表，仅 table 预设生效；变更改变分段结构，必须整库重建。</summary>
    public int? TableRowsPerChunk { get; set; }

    /// <summary>库级查询增强开关：开启后召回测试可启用多查询扩展；纯查询期策略，不进 digest、不触发重建。</summary>
    public bool QueryExpansionEnabled { get; set; }

    /// <summary>库级查询扩展模型键；null=取全局默认文本模型；不使用会话模型（预览链路无会话语义）。</summary>
    public string? QueryExpansionModelKey { get; set; }

    /// <summary>库级 Claim Filter 开关；null=沿用全局默认（关闭）；纯问答期策略，不进 digest、不触发重建。</summary>
    public bool? ClaimFilterEnabled { get; set; }

    /// <summary>库级图谱抽取开关；<c>null</c>=沿用全局 <c>Ai:Rag:Compile:GraphEnabled</c>；变更必须整库重编。</summary>
    public bool? GraphEnabled { get; set; }

    /// <summary>库级本体断言抽取开关；<c>null</c>=沿用全局 <c>Ai:Rag:Compile:OntologyEnabled</c>；变更必须整库重编。</summary>
    public bool? OntologyEnabled { get; set; }

    /// <summary>库级 Claim 编译开关；<c>null</c>=沿用全局 <c>Ai:Rag:Compile:Claims:Enabled</c>；变更必须整库重编。</summary>
    public bool? ClaimsEnabled { get; set; }

    /// <summary>库级编译总开关；<c>null</c>=沿用全局 <c>Ai:Rag:Compile:Enabled</c>；关闭后编译请求入队即跳过且不调用模型。</summary>
    public bool? CompileEnabled { get; set; }

    /// <summary>上次全量重建索引时间（UTC）；仅由全量重建命令写入，用于运维诊断，不进 digest。</summary>
    public DateTime? LastFullRebuildAt { get; set; }

    /// <summary>
    /// 库级生效的切块管线版本主键；<c>null</c>=未绑定，沿用库级切块字段。
    /// <para>绑定后管线快照是唯一切块来源，库级 ChunkTargetChars/Overlap/Preset 不再参与 digest 与切块。</para>
    /// </summary>
    public long? ActivePipelineVersionId { get; set; }

    /// <summary>新建知识库；校验名称、描述、模型标识与编码，初始版本为 1。</summary>
    public static AiKnowledgeBase Create(string name, string? description, string embeddingModelKey, long ownerId,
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
        return new AiKnowledgeBase
        {
            Code = code.Trim(),
            Name = name.Trim(),
            Description = description,
            EmbeddingModelKey = embeddingModelKey.Trim(),
            OwnerId = ownerId,
            Version = 1
        };
    }

    /// <summary>更新知识库名称与描述。</summary>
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

    /// <summary>更换 Embedding 模型；调用方需按新模型重建索引。</summary>
    public void ChangeEmbeddingModel(string embeddingModelKey)
    {
        if (string.IsNullOrWhiteSpace(embeddingModelKey) || embeddingModelKey.Trim().Length > MaxModelKeyLength)
        {
            throw new DomainException("请选择有效的 Embedding 模型");
        }
        EmbeddingModelKey = embeddingModelKey.Trim();
    }

    /// <summary>设置库级重排模型（null=清除）；只影响查询期排序，不改分段/向量目标，无需重建索引。</summary>
    public void ChangeRerankModel(string? rerankModelKey)
    {
        if (rerankModelKey is { Length: > MaxModelKeyLength })
        {
            throw new DomainException($"重排模型标识不能超过 {MaxModelKeyLength} 个字符");
        }

        RerankModelKey = string.IsNullOrWhiteSpace(rerankModelKey) ? null : rerankModelKey.Trim();
    }

    /// <summary>
    /// 设置库级分块数值覆盖（null=清除，回到全局值）；返回是否变化——变化即已有分段与新配置不一致，调用方须整库重建。
    /// 取值域与配对校验见 AiKnowledgeChunkSizing。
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

    /// <summary>设置库级元数据 schema（null=清除）；返回是否变化——变化意味着已有文档元数据与新 schema 不一致，应重建索引。</summary>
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

    /// <summary>设置库级父子分块开关（null=沿用全局）；变化即改变分段结构，调用方必须整库重建索引。</summary>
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

    /// <summary>设置库级 Claim Filter 开关（null=沿用全局）；问答期策略，变更不触发重建。</summary>
    public bool ChangeClaimFilter(bool? enabled)
    {
        if (enabled == ClaimFilterEnabled)
        {
            return false;
        }

        ClaimFilterEnabled = enabled;
        return true;
    }

    /// <summary>设置库级表格行粒度（null/0=关闭，自动整表）；合法区间 1–1000，变更必须触发整库重建。</summary>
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

    /// <summary>设置库级查询增强开关与扩展模型键；纯查询期策略，变更不触发重建。</summary>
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

    /// <summary>设置库级图谱抽取开关（<c>null</c>=清除覆盖、沿用全局）；返回是否变化——变化即编译输入改变，调用方须整库重编。</summary>
    public bool ChangeGraphEnabled(bool? enabled)
    {
        if (enabled == GraphEnabled)
        {
            return false;
        }

        GraphEnabled = enabled;
        return true;
    }

    /// <summary>设置库级本体断言抽取开关（<c>null</c>=清除覆盖、沿用全局）；返回是否变化——变化即编译输入改变，调用方须整库重编。</summary>
    public bool ChangeOntologyEnabled(bool? enabled)
    {
        if (enabled == OntologyEnabled)
        {
            return false;
        }

        OntologyEnabled = enabled;
        return true;
    }

    /// <summary>设置库级 Claim 编译开关（<c>null</c>=清除覆盖、沿用全局）；返回是否变化——变化即编译输入改变，调用方须整库重编。</summary>
    public bool ChangeClaimsEnabled(bool? enabled)
    {
        if (enabled == ClaimsEnabled)
        {
            return false;
        }

        ClaimsEnabled = enabled;
        return true;
    }

    /// <summary>设置库级编译总开关（<c>null</c>=清除覆盖、沿用全局）；返回是否变化——变化即编译行为改变，调用方须整库重编。</summary>
    public bool ChangeCompileEnabled(bool? enabled)
    {
        if (enabled == CompileEnabled)
        {
            return false;
        }

        CompileEnabled = enabled;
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

    /// <summary>
    /// 一次性写入库级设置，返回是否需要整库重建索引：分段结构与向量目标变化必须重建，查询期策略不参与。
    /// 新建与更新共用同一入口，变更清单不再由调用方逐项维护。
    /// <para>编译输入开关（图谱/本体/Claim）不在此处写入：通用更新路径不允许改这几项，
    /// 只有新建与编译设置端点经 <see cref="ApplyCompileSettings"/> 显式变更并触发重编。</para>
    /// </summary>
    public bool ApplySettings(IAiKnowledgeSettings settings)
    {
        var sizingChanged = ChangeChunkSizing(settings.ChunkTargetChars, settings.ChunkOverlapChars);
        var schemaChanged = ChangeMetadataSchema(settings.MetadataSchemaJson);
        var presetChanged = ChangeChunkingPreset(settings.ChunkingPreset);
        var overlapChanged = ChangeChunkOverlapPercent(settings.ChunkOverlapPercent);
        var questionsChanged = ChangeAutoQuestions(settings.AutoQuestions);
        var parentChildChanged = ChangeParentChild(settings.ParentChild);
        // 先定纯向量开关再写权重：开启纯向量时权重只能为 1 或空，反过来会误拒"关闭纯向量并同时设权重"。
        ChangeVectorOnly(settings.VectorOnly);
        ChangeVectorSimilarityWeight(settings.VectorSimilarityWeight);
        ChangeRankFeature(settings.RankFeatureEnabled ?? false);
        var tableRowsChanged = ChangeTableRowsPerChunk(settings.TableRowsPerChunk);
        ChangeQueryExpansion(settings.QueryExpansionEnabled, settings.QueryExpansionModelKey);
        ChangeClaimFilter(settings.ClaimFilterEnabled);
        ChangeDefaultOcrMode(settings.DefaultOcrMode);
        ChangeVisualModel(settings.VisualModelKey);
        return sizingChanged || schemaChanged || presetChanged || overlapChanged || questionsChanged
               || parentChildChanged || tableRowsChanged;
    }

    /// <summary>
    /// 写入编译输入开关（图谱/本体/Claim 覆盖）：变化即编译输入改变，调用方必须整库 force 重编；
    /// 通用知识库更新不得调用本方法，避免静默清除覆盖或改了开关不重编。
    /// </summary>
    public void ApplyCompileSettings(IAiKnowledgeSettings settings)
    {
        ChangeCompileEnabled(settings.CompileEnabled);
        ChangeGraphEnabled(settings.GraphEnabled);
        ChangeOntologyEnabled(settings.OntologyEnabled);
        ChangeClaimsEnabled(settings.ClaimsEnabled);
    }

    /// <summary>
    /// 绑定切块管线版本；返回是否变化——变化即切块输入改变，调用方必须整库重建索引。
    /// 同一库只允许一个生效绑定，重复绑定同一版本为无操作。
    /// </summary>
    public bool BindActivePipeline(long? pipelineVersionId)
    {
        if (pipelineVersionId is <= 0)
        {
            throw new DomainException("切块管线版本主键无效");
        }
        if (ActivePipelineVersionId == pipelineVersionId)
        {
            return false;
        }

        ActivePipelineVersionId = pipelineVersionId;
        return true;
    }

    /// <summary>解绑切块管线，回到库级切块字段；返回是否变化（变化必须整库重建）。</summary>
    public bool UnbindActivePipeline()
    {
        if (ActivePipelineVersionId is null)
        {
            return false;
        }

        ActivePipelineVersionId = null;
        return true;
    }

    /// <summary>停用知识库。</summary>
    public void Disable() => Status = AiKnowledgeStatus.Disabled;

    /// <summary>启用知识库。</summary>
    public void Enable() => Status = AiKnowledgeStatus.Enabled;
}
