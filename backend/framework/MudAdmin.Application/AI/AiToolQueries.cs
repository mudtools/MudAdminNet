using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.AI;

/// <summary>AI 工具清单（GET /ai/tool/list）</summary>
public sealed record GetAiToolListQuery : IQuery<AiToolListResult>;

/// <summary>可授权角色分页搜索（GET /ai/tool/roles；仅返回存在且启用的角色）</summary>
public sealed record GetAiToolRoleOptionsQuery(string? Keyword, int PageNum, int PageSize)
    : IQuery<PageResult<AiToolRoleOption>>;

/// <summary>编排节点可选普通工具候选（GET /ai/tool/options；当前用户运行期可见且剔除 mcp/agent/skill）</summary>
public sealed record GetAiToolOptionsQuery : IQuery<AiToolOptionListResult>;
