namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 库级设置项的共同形状：新建/更新命令体与实体设置写入共用。
/// 新增设置位必须同时出现在此处、两个命令体与方法体，避免三处字段清单各自漂移。
/// </summary>
public interface IAiKnowledgeSettings
{
    /// <summary>知识库级分块目标字符数覆盖；<c>null</c> 表示沿用全局值。</summary>
    int? ChunkTargetChars { get; set; }

    /// <summary>知识库级分块重叠字符数覆盖；<c>null</c> 表示沿用全局值。</summary>
    int? ChunkOverlapChars { get; set; }

    /// <summary>库级文档元数据 schema；<c>null</c> 表示未声明。</summary>
    string? MetadataSchemaJson { get; set; }

    /// <summary>库级分块预设；<c>null</c> 表示沿用全局策略。</summary>
    string? ChunkingPreset { get; set; }

    /// <summary>库级重叠百分比（0–50）；非空时优先于固定重叠字符数。</summary>
    int? ChunkOverlapPercent { get; set; }

    /// <summary>库级问题生成开关；<c>null</c> 表示沿用全局开关。</summary>
    bool? AutoQuestions { get; set; }

    /// <summary>库级默认解析档位；<c>null</c> 表示沿用全局值。</summary>
    string? DefaultOcrMode { get; set; }

    /// <summary>库级视觉模型标识；<c>null</c> 表示取全局默认。</summary>
    string? VisualModelKey { get; set; }

    /// <summary>库级父子分块开关；<c>null</c> 表示沿用全局值。</summary>
    bool? ParentChild { get; set; }

    /// <summary>库级向量相似度权重（0~1）；<c>null</c> 表示沿用全局值。</summary>
    double? VectorSimilarityWeight { get; set; }

    /// <summary>库级纯向量开关；<c>null</c> 表示沿用全局值。</summary>
    bool? VectorOnly { get; set; }

    /// <summary>库级 rank feature 开关。</summary>
    bool? RankFeatureEnabled { get; set; }

    /// <summary>库级表格行粒度；<c>null</c> 表示自动整表。</summary>
    int? TableRowsPerChunk { get; set; }

    /// <summary>库级查询增强开关。</summary>
    bool QueryExpansionEnabled { get; set; }

    /// <summary>库级查询扩展模型键；<c>null</c> 表示取全局默认文本模型。</summary>
    string? QueryExpansionModelKey { get; set; }

    /// <summary>库级 Claim Filter 开关；<c>null</c> 表示沿用全局默认（关闭）。</summary>
    bool? ClaimFilterEnabled { get; set; }

    /// <summary>库级图谱抽取开关；<c>null</c>=清除覆盖、运行时沿用全局；变更后由设置端点主动触发整库重编。</summary>
    bool? GraphEnabled { get; set; }

    /// <summary>库级本体断言抽取开关；<c>null</c>=清除覆盖、运行时沿用全局；变更后由设置端点主动触发整库重编。</summary>
    bool? OntologyEnabled { get; set; }

    bool? ClaimsEnabled { get; set; }

    /// <summary>库级编译总开关；<c>null</c>=清除覆盖、运行时沿用全局；变更后由设置端点主动触发整库重编。</summary>
    bool? CompileEnabled { get; set; }
}
