import type { ID } from '@/api/common';

/** 单模型单场景用量（运营看板一行，与后端 AiUsageItem 对齐） */
export interface AiUsageItem {
  modelKey: string;
  modelName?: null | string;
  /** 场景标识（chat / index / retrieval / memory；历史空值按对话归并） */
  scene: string;
  calls: number;
  failures: number;
  inputTokens: number;
  outputTokens: number;
  avgDurationMs: number;
}

/** 用量总览（GET /ai/usage/overview；successRate 为 0~1 的比例） */
export interface AiUsageOverview {
  days: number;
  totalCalls: number;
  failures: number;
  successRate: number;
  degradedCalls: number;
  inputTokens: number;
  outputTokens: number;
  avgDurationMs: number;
  items: AiUsageItem[];
}

/** 单条用量明细（GET /ai/usage/records；与后端 AiUsageRecord 对齐） */
export interface AiUsageRecord {
  id: ID;
  /** 调用时间（UTC，展示时转本地时区） */
  createTime?: null | string;
  userId: ID;
  /** 发起用户昵称；查不到时为空 */
  userName?: null | string;
  modelKey: string;
  modelName?: null | string;
  /** 场景标识（chat / index / retrieval / memory；历史空值按对话归并） */
  scene: string;
  success: boolean;
  stream: boolean;
  /** 降级来源；未降级为空 */
  degradedFrom?: null | string;
  inputTokens: number;
  outputTokens: number;
  durationMs: number;
  /** 子智能体调用：贡献 Token，不计调用次数 */
  isSubCall: boolean;
}
