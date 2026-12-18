using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>提示词分页（标识/名称模糊及跨列关键字）。</summary>
public sealed record GetSysAiPromptPageQuery(PageQuery Page, SysAiPromptQueryBo Query, string? Keyword)
    : IQuery<PageResult<SysAiPromptVo>>;

public sealed record GetSysAiPromptQuery(long Id) : IQuery<SysAiPromptVo?>;

/// <summary>提示词版本历史（元数据 + 最新版正文；<paramref name="IncludeVersion"/> 指定时额外回填该版正文）。</summary>
public sealed record GetSysAiPromptVersionsQuery(long PromptId, int? IncludeVersion = null)
    : IQuery<IReadOnlyList<SysAiPromptVersionVo>>;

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
