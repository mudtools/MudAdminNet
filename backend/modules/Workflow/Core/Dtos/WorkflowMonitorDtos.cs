namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>流程监控概览（近 30 天实例 + 当前待办/到期事件 + 趋势）</summary>
public class WorkflowMonitorOverviewVo
{
    /// <summary>统计时间（UTC）</summary>
    public DateTime GeneratedAt { get; set; }

    /// <summary>近 30 天实例总数</summary>
    public int TotalInstances { get; set; }

    /// <summary>进行中实例数（draft/waiting/back/cancel）</summary>
    public int ActiveInstances { get; set; }

    /// <summary>已结束实例数（finish/invalid/termination）</summary>
    public int FinishedInstances { get; set; }

    /// <summary>当前待办任务数（全量）</summary>
    public int PendingTasks { get; set; }

    /// <summary>已到期未处理的事件等待数</summary>
    public int DueEventWaits { get; set; }

    /// <summary>今日发起实例数</summary>
    public int TodayStarted { get; set; }

    /// <summary>今日结束实例数</summary>
    public int TodayFinished { get; set; }

    /// <summary>近 30 天已完成实例平均耗时（分钟）</summary>
    public double AvgDurationMinutes { get; set; }

    /// <summary>近 30 天自动通过占比（0~1）</summary>
    public double AutoPassRate { get; set; }

    /// <summary>实例状态分布（近 30 天）</summary>
    public IReadOnlyList<WorkflowMonitorStatusItemVo> StatusDistribution { get; set; } = [];

    /// <summary>每日发起/结束趋势</summary>
    public IReadOnlyList<WorkflowMonitorTrendItemVo> DailyTrend { get; set; } = [];
}

/// <summary>实例状态分布项</summary>
public class WorkflowMonitorStatusItemVo
{
    /// <summary>状态编码（wf_business_status）</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>状态名称</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>实例数</summary>
    public int Count { get; set; }
}

/// <summary>每日趋势项</summary>
public class WorkflowMonitorTrendItemVo
{
    /// <summary>日期（yyyy-MM-dd）</summary>
    public string Date { get; set; } = string.Empty;

    /// <summary>发起数</summary>
    public int Started { get; set; }

    /// <summary>结束数</summary>
    public int Finished { get; set; }
}
