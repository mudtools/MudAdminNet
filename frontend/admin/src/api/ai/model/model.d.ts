import type { ID, PageQuery } from '@/api/common';

/** AI 模型类型：每种类型独立维护默认模型 */
export type AiModelType = 'Chat' | 'Embedding' | 'Rerank';

/** 模型列表查询条件（与后端 SysAiModelQueryBo 对齐） */
export interface AiModelListQuery extends PageQuery {
  displayName?: string;
  keyword?: string;
  modelKey?: string;
  modelType?: AiModelType;
  /** 0 启用 / 1 停用；空 = 全部 */
  status?: string;
}

/** AI 模型（与后端 SysAiModelVo 对齐；密钥只回掩码，永不下发明文） */
export interface AiModel {
  /** 缺省按 Chat 处理，兼容后端字段上线前的存量记录 */
  modelType?: AiModelType;
  id: ID;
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
  /** 上下文窗口 token 上限（0/空 = 未配置，按会话预算折算） */
  contextWindowTokens?: number;
  systemPrompt?: string;
  /** Chat 采样温度，范围 [0, 2] */
  temperature?: null | number;
  /** Chat 核采样，范围 (0, 1] */
  topP?: null | number;
  /** Chat 最大输出 token，必须为正整数 */
  maxOutputTokens?: null | number;
  /** Embedding 输出维度，Embedding 类型必填 */
  dimension?: null | number;
  /** Chat 推理档位：none/low/medium/high/extra_high；空 = 不启用 */
  reasoningEffort?: null | string;
  /** Chat 思考输出：none/summary/full；空 = 不启用 */
  reasoningOutput?: null | string;
  /** Y/N */
  supportsTools?: string;
  /** Y/N：是否支持图片输入（视觉模型；对话附件据此放行图片） */
  supportsVision?: string;
  /** 0 启用 1 停用 */
  status?: string;
  /** Y/N */
  isDefault?: string;
  /**
   * 有序降级链（≤3 层）：主模型失败时按数组顺序依次重试，空 = 不降级。
   * 后端在保存与运行时都会校验目标存在且为启用中的 Chat 模型。
   */
  fallbackChain?: null | string[];
  /**
   * 模型级默认额度（0 = 不限；两个维度至少一个 > 0 才有意义）：
   * 仅对话链路生效，未单独配置用户/部门额度时按该值执行。
   */
  dailyCallLimit?: number;
  /** 每用户每日 token 上限（0 = 不限） */
  dailyTokenLimit?: number;
  remark?: string;
  createTime?: string;
  updateTime?: string;
}

/**
 * 模型模板预设行（与后端 AiProviderModelPresetVo 对齐）：
 * 模型页「从模板快速填充」的后端唯一真源。
 */
export interface AiProviderModelPreset {
  /** 供应商标识（如 deepseek/qwen/ollama） */
  provider: string;
  /** Chat/Embedding/Rerank */
  modelType: AiModelType;
  /** 上游模型名 */
  modelName: string;
  /** 向量维度（仅 Embedding） */
  dimension?: null | number;
  /** 是否支持工具调用（仅 Chat） */
  supportsTools?: boolean;
  /** OpenAI 兼容根地址（可空，由用户填写） */
  baseUrl?: null | string;
  /** 官方文档链接 */
  docsUrl?: null | string;
  /** 排序权重（小在前） */
  sort?: number;
}

/**
 * 连通性测试入参（POST /ai/model/test）：
 * - 只带 `id` → 测试已落库模型（类型以库中记录为准）；
 * - 带 `baseUrl`+`modelName` → 保存前测草稿（不落库、不记用量）；
 * - `modelType` 缺省按 Chat；Embedding 必须带 `dimension`；
 * - `apiKey` 留空且带 `id` 时复用已存密钥（与"编辑时留空 = 不修改"同义）。
 */
export interface AiModelTestPayload {
  id?: ID;
  baseUrl?: string;
  modelName?: string;
  apiKey?: string;
  timeoutSeconds?: number;
  modelType?: AiModelType;
  dimension?: number;
}

/** 连通性测试结果（仅管理员可见） */
export interface AiModelTestResult {
  success: boolean;
  /** 后端 long 统一序列化为字符串，避免 JS 精度问题；仅用于展示 */
  latencyMs: number | string;
  message?: string;
}
