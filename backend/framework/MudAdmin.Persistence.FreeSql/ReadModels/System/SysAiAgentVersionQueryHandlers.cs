using System.Globalization;

using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>版本列表/详情读模型；知识、MCP、子智能体与技能引用只从归一关系表批量回填。</summary>
public sealed class GetSysAiAgentVersionsQueryHandler(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore skillStore)
    : IQueryHandler<GetSysAiAgentVersionsQuery, IReadOnlyList<SysAiAgentVersionVo>>
{
    public async ValueTask<IReadOnlyList<SysAiAgentVersionVo>> Handle(GetSysAiAgentVersionsQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await fsql.Select<SysAiAgentVersion>().Where(a => a.AgentId == query.AgentId)
            .OrderByDescending(a => a.VersionNo).ToListAsync(cancellationToken);
        return await SysAiAssetMapper.ToVersionVosAsync(knowledgeStore, mcpStore, subAgentStore, skillStore, rows,
            cancellationToken);
    }
}

public sealed class GetSysAiAgentVersionQueryHandler(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore skillStore)
    : IQueryHandler<GetSysAiAgentVersionQuery, SysAiAgentVersionVo?>
{
    public async ValueTask<SysAiAgentVersionVo?> Handle(GetSysAiAgentVersionQuery query,
        CancellationToken cancellationToken)
    {
        var row = await fsql.Select<SysAiAgentVersion>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }
        var items = await SysAiAssetMapper.ToVersionVosAsync(knowledgeStore, mcpStore, subAgentStore, skillStore, [row],
            cancellationToken);
        return items[0];
    }
}

public sealed class GetSysAiAgentVersionCompareQueryHandler(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore skillStore)
    : IQueryHandler<GetSysAiAgentVersionCompareQuery, SysAiAgentVersionCompareResult>
{
    public async ValueTask<SysAiAgentVersionCompareResult> Handle(GetSysAiAgentVersionCompareQuery query,
        CancellationToken cancellationToken)
    {
        var baseVersion = await fsql.Select<SysAiAgentVersion>()
            .Where(version => version.Id == query.BaseVersionId).FirstAsync(cancellationToken);
        var targetVersion = await fsql.Select<SysAiAgentVersion>()
            .Where(version => version.Id == query.TargetVersionId).FirstAsync(cancellationToken);
        if (baseVersion is null || targetVersion is null)
        {
            throw new ServiceException("对比的智能体版本不存在");
        }
        if (baseVersion.AgentId != targetVersion.AgentId)
        {
            throw new ServiceException("只能对比同一智能体的版本");
        }

        var baseKnowledgeIds = await knowledgeStore.GetIdsAsync(baseVersion.Id, cancellationToken);
        var targetKnowledgeIds = await knowledgeStore.GetIdsAsync(targetVersion.Id, cancellationToken);
        var baseMcpServerIds = await mcpStore.GetServerIdsAsync(baseVersion.Id, cancellationToken);
        var targetMcpServerIds = await mcpStore.GetServerIdsAsync(targetVersion.Id, cancellationToken);
        var baseSubAgentIds = await subAgentStore.GetSubAgentIdsAsync(baseVersion.Id, cancellationToken);
        var targetSubAgentIds = await subAgentStore.GetSubAgentIdsAsync(targetVersion.Id, cancellationToken);
        var baseSkillBindings = await skillStore.GetBindingsAsync(baseVersion.Id, cancellationToken);
        var targetSkillBindings = await skillStore.GetBindingsAsync(targetVersion.Id, cancellationToken);
        return new SysAiAgentVersionCompareResult(
            baseVersion.Id,
            baseVersion.VersionNo,
            baseVersion.ConfigHash,
            targetVersion.Id,
            targetVersion.VersionNo,
            targetVersion.ConfigHash,
            AiAgentConfigComparer.CompareVersions(baseVersion.ConfigJson, targetVersion.ConfigJson,
                new AiAgentVersionRefs(baseKnowledgeIds,
                    baseMcpServerIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray(),
                    baseSubAgentIds, baseSkillBindings.Select(binding => binding.SkillVersionId).ToArray()),
                new AiAgentVersionRefs(targetKnowledgeIds,
                    targetMcpServerIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray(),
                    targetSubAgentIds, targetSkillBindings.Select(binding => binding.SkillVersionId).ToArray())));
    }
}
