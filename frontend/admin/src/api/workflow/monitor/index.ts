import type { WorkflowMonitorOverview } from './model';

import { alovaInstance } from '@/utils/http';

/**
 * 流程监控概览（近 30 天实例 + 当前待办/到期事件 + 每日趋势）
 * @param params trendDays 趋势天数（默认 14，后端上限 30）
 */
export function workflowMonitorOverview(params?: { trendDays?: number }) {
  return alovaInstance.get<WorkflowMonitorOverview>(
    '/workflow/monitor/overview',
    { params },
  );
}
