using Mediator;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Automation;

/// <summary>
/// 运行记录列表查询：筛选条件全部可选；可见范围由读模型按当前用户注入（非超管限本人归属）。
/// </summary>
public sealed record GetAiAgentRunListQuery(AiAgentRunListFilter Filter)
    : IQuery<PageResult<AiAgentRunListItem>>;

/// <summary>运行记录详情查询：不存在或不可见返回 null（越权与不存在同语义）。</summary>
public sealed record GetAiAgentRunDetailsQuery(long Id) : IQuery<AiAgentRunDetails?>;

/// <summary>
/// 运行轨迹查询（P3）：按 <c>agent_version_id</c> 回溯的轮次 / 提案 / 工具调用 / 用量聚合；
/// 不存在或不可见返回 null。<paramref name="TurnLimit"/> / <paramref name="ProposalLimit"/> 为展示条数上限。
/// </summary>
public sealed record GetAiAgentRunTrailQuery(long Id, int TurnLimit = 100, int ProposalLimit = 100)
    : IQuery<AiAgentRunTrailResult?>;
