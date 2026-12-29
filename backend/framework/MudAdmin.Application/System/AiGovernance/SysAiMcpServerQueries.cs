using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;

/// <summary>MCP 服务分页。</summary>
public sealed record GetSysAiMcpServerPageQuery(PageQuery Page, SysAiMcpServerQueryBo Query,
    string? Keyword = null) : IQuery<PageResult<SysAiMcpServerVo>>;

/// <summary>MCP 服务详情。</summary>
public sealed record GetSysAiMcpServerQuery(long Id) : IQuery<SysAiMcpServerVo?>;

/// <summary>MCP 服务连通性探针；用例层只调用端口。</summary>
public sealed record ProbeSysAiMcpServerQuery(SysAiMcpServerProbeBo Body)
    : IQuery<SysAiMcpServerProbeVo>;

