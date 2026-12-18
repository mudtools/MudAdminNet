namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 库级设置项的共同形状：新建/更新命令体与实体设置写入共用。
/// 新增设置位必须同时出现在此处、两个命令体与方法体，避免三处字段清单各自漂移。
/// </summary>
public interface IAiKnowledgeSettings
{
    int? ChunkTargetChars { get; set; }

    int? ChunkOverlapChars { get; set; }

    string? MetadataSchemaJson { get; set; }

    string? ChunkingPreset { get; set; }

    int? ChunkOverlapPercent { get; set; }

    bool? AutoQuestions { get; set; }

    string? DefaultOcrMode { get; set; }

    string? VisualModelKey { get; set; }

    bool? ParentChild { get; set; }

    double? VectorSimilarityWeight { get; set; }

    bool? VectorOnly { get; set; }

    bool? RankFeatureEnabled { get; set; }

    int? TableRowsPerChunk { get; set; }

    bool QueryExpansionEnabled { get; set; }

    string? QueryExpansionModelKey { get; set; }
}
