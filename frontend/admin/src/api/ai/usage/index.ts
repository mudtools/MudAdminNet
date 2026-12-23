import type { ID, PageResult } from '@/api/common';

import type {
  AiFeedbackOverview,
  AiFeedbackQueryFilter,
  AiFeedbackRecordItem,
  AiUsageDimension,
  AiUsageOverview,
  AiUsageRecord,
} from './model';

import { runtime } from '@/runtime';

enum Api {
  feedbackList = '/ai/feedback/list',
  feedbackOverview = '/ai/feedback/overview',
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

/**
 * 回答反馈总览（权限码 ai:usage:list；days 为统计窗口天数，后端夹在 [1, 90]）。
 * 比率字段分母为 0 时后端返回 null，页面展示「—」。
 */
export function aiFeedbackOverview(days = 7) {
  return runtime.http.get<AiFeedbackOverview>(Api.feedbackOverview, {
    params: { days },
  });
}

/**
 * 回答反馈明细分页（权限码 ai:usage:list；仅已评价轮次，默认反馈时间倒序）。
 * 显式 beginTime/endTime 优先于 days 回退窗口，与后端 ResolveWindow 语义一致。
 */
export function aiFeedbackList(params: AiFeedbackQueryFilter = {}) {
  const query: Record<string, unknown> = {
    pageNum: params.pageNum ?? 1,
    pageSize: params.pageSize ?? 20,
  };
  for (const [key, value] of Object.entries(params)) {
    if (key === 'pageNum' || key === 'pageSize') {
      continue;
    }
    if (value !== null && value !== undefined) {
      query[key] = value;
    }
  }
  return runtime.http.get<PageResult<AiFeedbackRecordItem>>(Api.feedbackList, {
    params: query,
  });
}
