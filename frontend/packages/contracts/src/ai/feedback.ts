/**
 * AI 回答反馈共享契约与运行态守卫（三端唯一来源）。
 *
 * 与后端对应关系：
 * - `AI_FEEDBACK_RATINGS` / `isAiFeedbackRating` → `AiFeedbackRatings`
 * - `AI_FEEDBACK_REASON_CODES` / `AI_FEEDBACK_REASONS` / `AI_FEEDBACK_MAX_*` → `AiFeedbackReasons`
 * - `AiTurnFeedback` / `SetAiTurnFeedbackRequest` → 会话反馈端点 DTO
 *
 * 本文件只含常量、纯函数与类型，禁止引入任何运行时依赖。
 */

/** 反馈评级（与后端 AiFeedbackRatings 对齐）。 */
export const AI_FEEDBACK_RATINGS = ['good', 'bad'] as const;

export type AiFeedbackRating = (typeof AI_FEEDBACK_RATINGS)[number];

export function isAiFeedbackRating(
  value: null | string | undefined,
): value is AiFeedbackRating {
  return value === 'good' || value === 'bad';
}

/** 反馈原因标签稳定码（禁止自由录入未知码；前后端共享同一清单）。 */
export const AI_FEEDBACK_REASON_CODES = [
  'incorrect',
  'irrelevant',
  'incomplete',
  'outdated',
  'citation_mismatch',
  'other',
] as const;

export type AiFeedbackReasonCode = (typeof AI_FEEDBACK_REASON_CODES)[number];

export interface AiFeedbackReasonOption {
  code: AiFeedbackReasonCode;
  label: string;
}

/**
 * 原因标签文案：三端只消费本常量，不在组件内重复硬编码枚举。
 */
export const AI_FEEDBACK_REASONS: readonly AiFeedbackReasonOption[] = [
  { code: 'incorrect', label: '内容错误' },
  { code: 'irrelevant', label: '答非所问' },
  { code: 'incomplete', label: '回答不完整' },
  { code: 'outdated', label: '信息过时' },
  { code: 'citation_mismatch', label: '引用不匹配' },
  { code: 'other', label: '其他' },
];

/** 单条反馈最多可勾选的原因标签数（与服务端 AiFeedbackReasons.MaxTagsPerFeedback 一致）。 */
export const AI_FEEDBACK_MAX_REASON_TAGS = 3;

/** 备注最大字符数（与服务端 AiFeedbackReasons.MaxCommentLength 一致）。 */
export const AI_FEEDBACK_MAX_COMMENT_LENGTH = 200;

/** 原因码是否合法（用于历史脏数据兜底过滤，未知码直接忽略）。 */
export function isAiFeedbackReasonCode(
  value: null | string | undefined,
): value is AiFeedbackReasonCode {
  return AI_FEEDBACK_REASON_CODES.includes(value as AiFeedbackReasonCode);
}

/** 原因码 → 中文文案；未知码原样返回，避免展示空白。 */
export function aiFeedbackReasonLabel(code: string): string {
  return AI_FEEDBACK_REASONS.find((item) => item.code === code)?.label ?? code;
}

/** 一条助手回答的反馈（会话归属人可见；未反馈为 null）。 */
export interface AiTurnFeedback {
  rating: AiFeedbackRating;
  /** 稳定码，已去重且 ≤3；缺省按空数组处理 */
  reasonTags: string[];
  comment?: null | string;
  /** 最近一次反馈时间（UTC ISO 8601） */
  updateTime?: null | string;
}

/** 提交/更新反馈请求体（PUT；幂等 upsert）。 */
export interface SetAiTurnFeedbackRequest {
  rating: AiFeedbackRating;
  reasonTags?: null | string[];
  comment?: null | string;
}
