namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 技能结构化元数据视图（frontmatter 可选字段的对外投影）。
/// 与领域记录解耦，避免 API 契约直接依赖领域程序集。
/// </summary>
public sealed record AiSkillMetadataDto(
    string? Version,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Intents,
    int Priority,
    IReadOnlyList<string> BoundTools,
    IReadOnlyList<string> RequiredPermissions,
    IReadOnlyList<string> McpServerIds,
    IReadOnlyList<string> Variables);
