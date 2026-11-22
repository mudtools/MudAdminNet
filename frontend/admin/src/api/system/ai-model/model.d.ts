/** AI 模型（与后端 SysAiModelVo 对齐；密钥只回掩码，永不下发明文） */
export interface AiModel {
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
  /** Y/N */
  supportsTools?: string;
  /** 0 启用 1 停用 */
  status?: string;
  /** Y/N */
  isDefault?: string;
  remark?: string;
  createTime?: string;
  updateTime?: string;
}

/** 连通性测试结果（仅管理员可见） */
export interface AiModelTestResult {
  success: boolean;
  latencyMs: number;
  message?: string;
}
