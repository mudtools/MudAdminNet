using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai;

/// <summary>
/// AI 用量总览（GET /ai/usage/overview；docs/需求说明-05-AI.md）：
/// <c>Days</c> 为统计窗口天数（含今天），由实现夹在 [1, 90]。
/// </summary>
/// <param name="Dimension">聚合维度：model（默认）/ user / dept</param>
/// <param name="UserId">可选用户过滤（用于用户 Tab 下钻）</param>
/// <param name="DeptId">可选部门过滤（用于部门 Tab 下钻）</param>
public sealed record GetAiUsageOverviewQuery(
    int Days,
    string? Dimension = null,
    long? UserId = null,
    long? DeptId = null) : IQuery<AiUsageOverview>;

/// <summary>
/// AI 用量明细（GET /ai/usage/records；docs/需求说明-05-AI.md）：
/// 按总览汇总行下钻，<c>Days</c> 窗口与总览一致（夹在 [1, 90]）。
/// <para><c>ModelKey</c> / <c>Scene</c> / <c>UserId</c> / <c>DeptId</c> 均可空，按需组合过滤；
/// 模型维度下钻传模型，用户 / 部门维度下钻传对应主键。Scene 为空按对话处理。</para>
/// </summary>
public sealed record GetAiUsageRecordsQuery(
    int Days,
    string? ModelKey = null,
    string? Scene = null,
    long? UserId = null,
    long? DeptId = null,
    int PageNum = 1,
    int PageSize = 20) : IQuery<PageResult<AiUsageRecord>>;
