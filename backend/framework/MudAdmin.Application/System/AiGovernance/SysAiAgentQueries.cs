using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;

/// <summary>智能体分页。</summary>
public sealed record GetSysAiAgentPageQuery(PageQuery Page, SysAiAgentQueryBo Query, string? Keyword)
    : IQuery<PageResult<SysAiAgentVo>>;

public sealed record GetSysAiAgentQuery(long Id) : IQuery<SysAiAgentVo?>;

/// <summary>版本列表与快照详情。</summary>
public sealed record GetSysAiAgentVersionsQuery(long AgentId) : IQuery<IReadOnlyList<SysAiAgentVersionVo>>;

public sealed record GetSysAiAgentVersionQuery(long Id) : IQuery<SysAiAgentVersionVo?>;

public sealed record GetSysAiAgentVersionCompareQuery(long BaseVersionId, long TargetVersionId)
    : IQuery<SysAiAgentVersionCompareResult>;

/// <summary>发布体检：与发布命令共用 AiAgentPublishValidator，只返回诊断。</summary>
public sealed record GetAiAgentPublishCheckQuery(long AgentId, long AgentVersionId)
    : IQuery<AiAgentPublishCheckResult>;
