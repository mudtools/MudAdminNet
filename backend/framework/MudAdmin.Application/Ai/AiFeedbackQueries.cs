using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 回答反馈总览（GET /ai/feedback/overview）：窗口内助手轮次与反馈分布。
/// <paramref name="Days"/> 为统计窗口天数（含今天），由实现夹在 [1, 90]，默认 7。
/// </summary>
public sealed record GetAiFeedbackOverviewQuery(int Days = 7) : IQuery<AiFeedbackOverview>;

/// <summary>
/// 回答反馈明细（GET /ai/feedback/list）：仅返回已评价的助手轮次，默认按反馈时间倒序分页。
/// <para>筛选：<paramref name="Rating"/>（good/bad）、模型、智能体、原因标签、时间区间；
/// 未显式传时间区间时回退到最近 <paramref name="Days"/> 天（夹在 [1,90]，默认 30），避免全表扫描。</para>
/// </summary>
public sealed record GetAiFeedbackListQuery(
    DateTime? BeginTime = null,
    DateTime? EndTime = null,
    string? Rating = null,
    string? ModelKey = null,
    long? AgentId = null,
    string? ReasonTag = null,
    int Days = 30,
    int PageNum = 1,
    int PageSize = 20) : IQuery<PageResult<AiFeedbackRecordItem>>;
