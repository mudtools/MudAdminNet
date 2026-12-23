import type { ID } from '@/api/common';

/*
 * 管理端反馈分析契约已上提到 @mud/contracts/ai（三端唯一来源）；
 * 此处保留 re-export，避免页面内引用路径与 contracts 脱节。
 */
export type {
  AiFeedbackOverview,
  AiFeedbackQueryFilter,
  AiFeedbackRecordItem,
} from '@mud/contracts/ai';

/** 用量聚合行维度：model 按模型 / user 按用户 / dept 按部门 */
export type AiUsageDimension = 'dept' | 'model' | 'user';

/** 用量聚合行（运营看板一行，与后端 AiUsageItem 对齐；非模型维度下模型字段为空） */
export interface AiUsageItem {
  dimension: AiUsageDimension;
  modelKey?: null | string;
  modelName?: null | string;
  /** 发起用户主键（仅 user 维度） */
  userId?: ID | null;
  /** 发起用户昵称（响应前翻译，仅 user 维度） */
  userName?: null | string;
  /** 发起部门主键（仅 dept 维度，取自用量行快照） */
  deptId?: ID | null;
  /** 发起部门名称（响应前翻译，仅 dept 维度） */
  deptName?: null | string;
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
  /** 发起部门主键（后台任务 / 历史行为空） */
  deptId?: ID | null;
  /** 发起部门名称；查不到时为空 */
  deptName?: null | string;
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
