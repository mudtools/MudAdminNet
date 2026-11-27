/** 单模型用量（运营看板一行，与后端 AiUsageItem 对齐） */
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
