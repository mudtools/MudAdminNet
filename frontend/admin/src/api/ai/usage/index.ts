import type { ID, PageResult } from '@/api/common';

import type { AiUsageDimension, AiUsageOverview, AiUsageRecord } from './model';

import { runtime } from '@/runtime';

enum Api {
  usageOverview = '/ai/usage/overview',
  usageRecords = '/ai/usage/records',
}

export interface AiUsageOverviewParams {
  days?: number;
  /** model（默认）/ user / dept */
  dimension?: AiUsageDimension;
  /** 用户维度下钻时传当前行主键 */
  userId?: ID | null;
  /** 部门维度下钻时传当前行主键 */
  deptId?: ID | null;
}

/** 用量总览（days 为统计窗口天数，后端夹在 [1, 90]；权限码 ai:usage:list，与模型配置分离） */
export function aiUsageOverview(params: AiUsageOverviewParams = {}) {
  const { days = 7, ...rest } = params;
  return runtime.http.get<AiUsageOverview>(Api.usageOverview, {
    params: { days, ...rest },
  });
}

export interface AiUsageRecordsParams {
  days: number;
  /** 模型维度下钻必填；用户 / 部门维度可空 */
  modelKey?: null | string;
  scene?: null | string;
  userId?: ID | null;
  deptId?: ID | null;
  pageNum: number;
  pageSize: number;
}

/** 用量明细分页（按总览汇总行下钻；窗口与总览一致，同样夹在 [1, 90]） */
export function aiUsageRecords(params: AiUsageRecordsParams) {
  return runtime.http.get<PageResult<AiUsageRecord>>(Api.usageRecords, {
    params,
  });
}
