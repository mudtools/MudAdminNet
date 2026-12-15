using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai;

/// <summary>
/// AI 用量总览（GET /ai/usage/overview；docs/需求说明-05-AI.md）：
/// <c>Days</c> 为统计窗口天数（含今天），由实现夹在 [1, 90]。
/// </summary>
public sealed record GetAiUsageOverviewQuery(int Days) : IQuery<AiUsageOverview>;

/// <summary>
/// AI 用量明细（GET /ai/usage/records；docs/需求说明-05-AI.md）：
/// 按总览「模型 + 场景」汇总行下钻，<c>Days</c> 窗口与总览一致（夹在 [1, 90]）；
/// <c>Scene</c> 为空按对话处理，历史行与总览口径保持一致。
/// </summary>
public sealed record GetAiUsageRecordsQuery(
    int Days,
    string ModelKey,
    string? Scene,
    int PageNum = 1,
    int PageSize = 20) : IQuery<PageResult<AiUsageRecord>>;
