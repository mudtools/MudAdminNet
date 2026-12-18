using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System.AiAsset.Normalize;

/// <summary>编排配置与治理配置的归一。</summary>
internal static class AiAgentOrchestrationNormalizer
{
    /// <summary>
    /// 编排配置归一：hierarchical 必须有 1–20 个不重复的子智能体标识（升序），single 直接清空；
    /// maxReferenceDepth 缺省 8，范围 1–8。
    /// <para>
    /// 来源显式区分空引用语义：快照回填允许为空（是否缺失由校验器裁决）；草稿入参空引用直接拒绝。
    /// </para>
    /// </summary>
    internal static AiAgentOrchestrationConfig Normalize(AiAgentOrchestrationConfig orchestration,
        string mode, AiAgentReferenceOrigin origin, IReadOnlyList<long>? subAgentIds)
    {
        if (orchestration.MaxMessages is < 1 or > 200)
        {
            throw new ServiceException("上下文中消息条数必须在 1–200 之间");
        }
        if (orchestration.MaxContextChars is < 1_000 or > 1_000_000)
        {
            throw new ServiceException("上下文字符预算必须在 1000–1000000 之间");
        }
        if (orchestration.MaxReferenceDepth is < 1 or > 8)
        {
            throw new ServiceException("引用深度必须在 1–8 之间");
        }

        IReadOnlyList<long>? normalizedSubAgentIds = null;
        if (string.Equals(mode, AiAgentModes.Hierarchical, StringComparison.Ordinal))
        {
            var declared = ResolveDeclaredSubAgentIds(orchestration, origin, subAgentIds);
            if (declared.Count > 20)
            {
                throw new ServiceException("子智能体最多 20 个");
            }
            if (declared.Any(id => id <= 0))
            {
                throw new ServiceException("子智能体标识必须大于零");
            }
            normalizedSubAgentIds = AiAgentRefNormalizer.Ids(declared);
        }

        return orchestration with
        {
            SubAgentIds = normalizedSubAgentIds,
            MaxReferenceDepth = orchestration.MaxReferenceDepth ?? 8
        };
    }

    /// <summary>治理配置归一：快照缺失视为允许；发布体检验证锁定语义不在此处（执行侧单点校验）。</summary>
    internal static AiAgentGovernanceConfig NormalizeGovernance(AiAgentGovernanceConfig? governance)
        => governance ?? new AiAgentGovernanceConfig();

    /// <summary>
    /// 按来源选取子智能体声明集合：快照回填以关系表为唯一真相（可为空集合）；
    /// 草稿入参只认配置声明，空即漏配。
    /// </summary>
    private static IReadOnlyList<long> ResolveDeclaredSubAgentIds(AiAgentOrchestrationConfig orchestration,
        AiAgentReferenceOrigin origin, IReadOnlyList<long>? subAgentIds)
        => origin == AiAgentReferenceOrigin.SnapshotBackfill
            ? subAgentIds ?? []
            : orchestration.SubAgentIds is { Count: > 0 } configured
                ? configured
                : throw new ServiceException("hierarchical 模式必须至少引用一个子智能体");
}
