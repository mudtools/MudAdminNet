using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.System.AiAsset;

/// <summary>
/// 一个智能体版本行的关系引用集合：知识库 / MCP / 子智能体 / 技能版本。
/// 四类引用一律以归一关系表为唯一真相，配置 JSON 不保存 ID，读取与比对时由本对象承载。
/// </summary>
public sealed record AiAgentVersionRefs(
    IReadOnlyList<long> KnowledgeIds,
    IReadOnlyList<string> McpServerIds,
    IReadOnlyList<long> SubAgentIds,
    IReadOnlyList<long> SkillVersionIds)
{
    /// <summary>从归一后的草稿配置提取四类引用；缺失段按空集合处理。</summary>
    public static AiAgentVersionRefs From(AiAgentDraftConfig config) => new(
        config.Knowledge?.Ids ?? [],
        config.Skills?.McpServerIds ?? [],
        config.Orchestration?.SubAgentIds ?? [],
        config.Skills?.SkillVersionIds ?? []);
}
