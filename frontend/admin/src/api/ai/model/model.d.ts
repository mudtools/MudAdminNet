/** AI 模型类型：每种类型独立维护默认模型 */
export type AiModelType = 'Chat' | 'Embedding' | 'Rerank';

/** AI 模型（与后端 SysAiModelVo 对齐；密钥只回掩码，永不下发明文） */
export interface AiModel {
  /** 缺省按 Chat 处理，兼容后端字段上线前的存量记录 */
  modelType?: AiModelType;
  id: number | string;
  modelKey: string;
  displayName: string;
  provider?: string;
  baseUrl: string;
  /** 仅提交用：留空表示保持原值 */
  apiKey?: string;
  /** 掩码（如 sk-****abcd） */
  apiKeyMasked?: string;
  hasApiKey?: boolean;
  modelName: string;
  timeoutSeconds?: number;
  maxContextMessages?: number;
  systemPrompt?: string;
  /** Chat 采样温度，范围 [0, 2] */
  temperature?: null | number;
  /** Chat 核采样，范围 (0, 1] */
  topP?: null | number;
  /** Chat 最大输出 token，必须为正整数 */
  maxOutputTokens?: null | number;
  /** Embedding 输出维度，Embedding 类型必填 */
  dimension?: null | number;
  /** Y/N */
  supportsTools?: string;
  /** Y/N：是否支持图片输入（视觉模型；对话附件据此放行图片） */
  supportsVision?: string;
  /** 0 启用 1 停用 */
  status?: string;
  /** Y/N */
  isDefault?: string;
  /** 降级模型标识（主模型首字节前失败时单层降级到该模型；空 = 不降级） */
  fallbackModelKey?: null | string;
  /** 每用户每日调用上限（0 = 不限） */
  dailyQuota?: number;
  remark?: string;
  createTime?: string;
  updateTime?: string;
}

/**
 * 连通性测试入参（POST /ai/model/test）：
 * - 只带 `id` → 测试已落库模型；
 * - 带 `baseUrl`+`modelName` → 保存前测草稿（不落库、不记用量）；
 * - `apiKey` 留空且带 `id` 时复用已存密钥（与"编辑时留空 = 不修改"同义）。
 */
export interface AiModelTestPayload {
  id?: number | string;
  baseUrl?: string;
  modelName?: string;
  apiKey?: string;
  timeoutSeconds?: number;
}

/** 连通性测试结果（仅管理员可见） */
export interface AiModelTestResult {
  success: boolean;
  latencyMs: number;
  message?: string;
}

/** 单模型用量（运营看板一行） */
export interface AiUsageItem {
  modelKey: string;
  modelName?: null | string;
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
