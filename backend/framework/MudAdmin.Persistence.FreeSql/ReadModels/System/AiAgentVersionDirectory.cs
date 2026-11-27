using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>知识模块使用的智能体版本目录，只暴露草稿与已发布状态，不传递核心实体。</summary>
public sealed class AiAgentVersionDirectory(IFreeSql fsql) : IAiAgentVersionDirectory
{
    public Task<bool> IsActiveAsync(long agentVersionId, CancellationToken ct = default)
        => fsql.Select<SysAiAgentVersion, SysAiAgent>()
            .InnerJoin<SysAiAgent>((version, agent) => agent.Id == version.AgentId)
            .Where((version, agent) => version.Id == agentVersionId
                                      && (version.Status == SysAiAgentVersion.Draft
                                          || version.Status == SysAiAgentVersion.Published)
                                      && agent.Status == SystemConstants.Normal)
            .AnyAsync(ct);

    public async Task<IReadOnlyList<long>> ListPublishedVersionIdsAsync(CancellationToken ct = default)
        => await fsql.Select<SysAiAgentVersion, SysAiAgent>()
            .InnerJoin<SysAiAgent>((version, agent) => agent.Id == version.AgentId)
            .Where((version, agent) => version.Status == SysAiAgentVersion.Published
                                      && agent.Status == SystemConstants.Normal)
            .ToListAsync((version, agent) => version.Id, ct);

    public async Task<IReadOnlyList<long>> ListActiveVersionIdsAsync(CancellationToken ct = default)
        => await fsql.Select<SysAiAgentVersion, SysAiAgent>()
            .InnerJoin<SysAiAgent>((version, agent) => agent.Id == version.AgentId)
            .Where((version, agent) => (version.Status == SysAiAgentVersion.Draft
                                       || version.Status == SysAiAgentVersion.Published)
                                      && agent.Status == SystemConstants.Normal)
            .ToListAsync((version, agent) => version.Id, ct);

    public async Task<IReadOnlyList<AiAgentVersionReference>> ListActiveVersionsAsync(CancellationToken ct = default)
        => await fsql.Select<SysAiAgentVersion, SysAiAgent>()
            .InnerJoin<SysAiAgent>((version, agent) => agent.Id == version.AgentId)
            .Where((version, agent) => (version.Status == SysAiAgentVersion.Draft
                                       || version.Status == SysAiAgentVersion.Published)
                                      && agent.Status == SystemConstants.Normal)
            .ToListAsync((version, agent) => new AiAgentVersionReference(agent.Id, agent.AgentKey, agent.Name,
                version.Id, version.VersionNo, version.Status), ct);
}
