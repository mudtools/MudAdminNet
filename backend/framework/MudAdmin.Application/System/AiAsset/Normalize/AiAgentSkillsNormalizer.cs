using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System.AiAsset.Normalize;

/// <summary>工具名、MCP 服务与技能版本引用的归一。</summary>
internal static class AiAgentSkillsNormalizer
{
    /// <summary>
    /// 工具名与 MCP / 技能引用归一。来源显式区分空引用语义：
    /// 快照回填以关系表为唯一真相（可为空集合），草稿入参只认配置声明（空即省略）。
    /// </summary>
    internal static AiAgentSkillsConfig Normalize(AiAgentSkillsConfig skills,
        AiAgentReferenceOrigin origin, IReadOnlyList<long>? externalSkillVersionIds = null)
        => skills with
        {
            ToolNames = AiAgentConfigNormalizer.NormalizeNames(skills.ToolNames, 100, 100, "工具"),
            McpServerIds = NormalizeMcpServerIds(skills.McpServerIds),
            SkillVersionIds = NormalizeSkillVersionIds(skills.SkillVersionIds, origin,
                externalSkillVersionIds)
        };

    private static long[]? NormalizeSkillVersionIds(IReadOnlyList<long>? declared,
        AiAgentReferenceOrigin origin, IReadOnlyList<long>? externalSkillVersionIds)
    {
        var source = origin == AiAgentReferenceOrigin.SnapshotBackfill
            ? externalSkillVersionIds ?? []
            : declared ?? [];
        if (source.Count > 50)
        {
            throw new ServiceException("单个智能体最多引用 50 个技能");
        }
        if (source.Any(id => id <= 0))
        {
            throw new ServiceException("技能版本标识必须大于零");
        }

        var normalized = AiAgentRefNormalizer.Ids(source);
        return origin == AiAgentReferenceOrigin.SnapshotBackfill || normalized.Length > 0 ? normalized : null;
    }

    private static string[]? NormalizeMcpServerIds(IReadOnlyList<string>? values)
    {
        if (values is null)
        {
            return null;
        }
        if (values.Count > 100)
        {
            throw new ServiceException("MCP 服务最多 100 项");
        }

        var normalized = AiAgentRefNormalizer.McpServerIds(values);
        return normalized.Length == 0 ? null : normalized;
    }
}
