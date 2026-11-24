/**
 * 流程监控契约：与后端 MudAdmin.Modules.Workflow/Dtos/WorkflowMonitorDtos.cs 1:1（camelCase）。
 * 概览为近 30 天实例聚合 + 当前待办/到期事件 + 每日趋势。
 */

/** 实例状态分布项 */
export interface WorkflowMonitorStatusItem {
  /** 状态编码（wf_business_status） */
  status: string;
  /** 状态名称 */
  label: string;
  count: number;
}

/** 每日趋势项 */
export interface WorkflowMonitorTrendItem {
  /** 日期（yyyy-MM-dd） */
  date: string;
  /** 发起数 */
  started: number;
  /** 结束数 */
  finished: number;
}

/** 流程监控概览 */
export interface WorkflowMonitorOverview {
  /** 统计时间（UTC） */
  generatedAt: string;
  totalInstances: number;
  activeInstances: number;
  finishedInstances: number;
  pendingTasks: number;
  dueEventWaits: number;
  todayStarted: number;
  todayFinished: number;
  /** 已完成实例平均耗时（分钟） */
  avgDurationMinutes: number;
  /** 自动通过占比（0~1） */
  autoPassRate: number;
  statusDistribution: WorkflowMonitorStatusItem[];
  dailyTrend: WorkflowMonitorTrendItem[];
}
