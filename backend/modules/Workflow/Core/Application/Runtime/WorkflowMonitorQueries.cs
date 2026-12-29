using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>流程监控概览（近 30 天实例统计 + 当前待办/到期事件 + 每日趋势；跨库内存聚合）</summary>
public sealed record GetWorkflowMonitorOverviewQuery(int TrendDays = 14) : IQuery<WorkflowMonitorOverviewVo>;
