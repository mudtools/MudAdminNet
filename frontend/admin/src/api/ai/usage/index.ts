import type { PageResult } from '@/api/common';

import type { AiUsageOverview, AiUsageRecord } from './model';

import { runtime } from '@/runtime';

enum Api {
  usageOverview = '/ai/usage/overview',
  usageRecords = '/ai/usage/records',
}

/** 用量总览（days 为统计窗口天数，后端夹在 [1, 90]；权限码 ai:usage:list，与模型配置分离） */
export function aiUsageOverview(days = 7) {
  return runtime.http.get<AiUsageOverview>(Api.usageOverview, {
    params: { days },
  });
}

export interface AiUsageRecordsParams {
  days: number;
  modelKey: string;
  scene: string;
  pageNum: number;
  pageSize: number;
}

/** 用量明细分页（按总览「模型 + 场景」汇总行下钻；窗口与总览一致，同样夹在 [1, 90]） */
export function aiUsageRecords(params: AiUsageRecordsParams) {
  return runtime.http.get<PageResult<AiUsageRecord>>(Api.usageRecords, {
    params,
  });
}
