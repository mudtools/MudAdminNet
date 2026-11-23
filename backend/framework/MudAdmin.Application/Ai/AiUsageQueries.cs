using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai;

/// <summary>
/// AI 用量总览（GET /ai/usage/overview；docs/ai-config-remediation-plan.md §5.3 / P3）：
/// <c>Days</c> 为统计窗口天数（含今天），由实现夹在 [1, 90]。
/// </summary>
public sealed record GetAiUsageOverviewQuery(int Days) : IQuery<AiUsageOverview>;
