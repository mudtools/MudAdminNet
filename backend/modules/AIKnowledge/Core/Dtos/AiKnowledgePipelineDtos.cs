namespace MudAdmin.Modules.AiKnowledge.Dtos;

/// <summary>
/// 新建切块管线版本入参。<see cref="Kind"/> 为 template 时只使用模板字段，为 dsl 时只使用
/// <see cref="DslJson"/>；另一组字段必须留空，避免「快照与 DSL 同时生效」的歧义。
/// </summary>
public sealed class AiKnowledgeChunkPipelineBo
{
    public string Name { get; set; } = "";

    /// <summary>种类：template（既有预设固化）/ dsl（白名单算子序列）。</summary>
    public string Kind { get; set; } = "";

    /// <summary>模板：库级分块预设；留空表示沿用全局策略。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>模板：分块目标字符数覆盖。</summary>
    public int? ChunkTargetChars { get; set; }

    /// <summary>模板：分块重叠字符数覆盖。</summary>
    public int? ChunkOverlapChars { get; set; }

    /// <summary>模板：重叠百分比（0–50）。</summary>
    public int? ChunkOverlapPercent { get; set; }

    /// <summary>模板：父子分块开关。</summary>
    public bool? ParentChild { get; set; }

    /// <summary>模板：表格行粒度（每块数据行数）。</summary>
    public int? TableRowsPerChunk { get; set; }

    /// <summary>DSL：白名单算子序列 JSON（闭集算子，服务端静态校验）。</summary>
    public string? DslJson { get; set; }
}

/// <summary>管线版本行（管理端列表与绑定选择器共用）。</summary>
public sealed record AiKnowledgeChunkPipelineVo(
    long Id,
    long KnowledgeId,
    string Name,
    string Kind,
    int PipelineVersion,
    string PipelineHash,
    bool Enabled,
    string? TemplateSnapshotJson,
    string? DslJson,
    DateTime? CreateTime,
    DateTime? UpdateTime);

/// <summary>
/// 库级管线绑定入参：<see cref="PipelineVersionId"/> 为空表示解绑，回到库级切块字段。
/// <see cref="Version"/> 为库行乐观并发版本。
/// </summary>
public sealed class AiKnowledgePipelineBindingBo
{
    public int Version { get; set; }

    public long? PipelineVersionId { get; set; }
}

/// <summary>人工切块边界提交入参：JSON 结构在服务端校验，坐标契约在索引期结合全文复验。</summary>
public sealed class AiKnowledgeManualBoundariesBo
{
    /// <summary>边界 JSON；空值表示清除人工边界。</summary>
    public string? BoundariesJson { get; set; }
}
