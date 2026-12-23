import type { AiModel, AiModelType } from '@/api/ai/model/model';

import { $t } from '@/locales';

export { AI_MODEL_TYPE_OPTIONS } from '@/components/ai-model-type/model-type';

export interface AiModelFormValues extends Partial<AiModel> {
  modelType: AiModelType;
}

export type AiModelFormErrors = Partial<
  Record<keyof AiModelFormValues, string>
>;

export function createAiModelFormValues(): AiModelFormValues {
  return {
    apiKey: '',
    baseUrl: '',
    dailyCallLimit: 0,
    dailyTokenLimit: 0,
    dimension: null,
    displayName: '',
    fallbackChain: [],
    id: undefined,
    isDefault: 'N',
    maxContextMessages: 0,
    contextWindowTokens: 0,
    maxOutputTokens: null,
    modelKey: '',
    modelName: '',
    modelType: 'Chat',
    provider: '',
    reasoningEffort: null,
    reasoningOutput: null,
    remark: '',
    status: '0',
    supportsTools: 'Y',
    supportsVision: 'N',
    systemPrompt: '',
    temperature: null,
    timeoutSeconds: 60,
    topP: null,
  };
}

/** 非 Chat 模型不提交 Chat 专属字段，避免后端把无意义参数带入运行时。 */
export function normalizeAiModelFormValues(
  values: AiModelFormValues,
  modelType: AiModelType,
): AiModelFormValues {
  if (modelType === 'Chat') {
    return {
      ...values,
      modelType,
      dimension: null,
      dailyCallLimit: values.dailyCallLimit ?? 0,
      dailyTokenLimit: values.dailyTokenLimit ?? 0,
      fallbackChain: normalizeFallbackChain(values.fallbackChain),
      reasoningEffort: values.reasoningEffort ?? null,
      reasoningOutput: values.reasoningOutput ?? null,
    };
  }
  return {
    ...values,
    modelType,
    // 额度只约束对话链路，非 Chat 模型不带额度字段
    dailyCallLimit: 0,
    dailyTokenLimit: 0,
    fallbackChain: [],
    maxOutputTokens: null,
    reasoningEffort: null,
    reasoningOutput: null,
    supportsTools: 'N',
    supportsVision: 'N',
    systemPrompt: '',
    temperature: null,
    topP: null,
    ...(modelType === 'Rerank' ? { dimension: null } : {}),
  };
}

/** 降级链上限：与后端 SysAiModelFallback 同口径（≤3 层）。 */
export const MAX_FALLBACK_CHAIN = 3;

/**
 * 归一化降级链：去空白、去重、保序、截到 3 层。
 * 非 Chat 用途一律清空（后端也不接受非 Chat 的降级配置）。
 */
export function normalizeFallbackChain(value?: null | string[]): string[] {
  if (!Array.isArray(value)) {
    return [];
  }
  const seen = new Set<string>();
  const result: string[] = [];
  for (const item of value) {
    const key = String(item ?? '').trim();
    if (!key || seen.has(key)) {
      continue;
    }
    seen.add(key);
    result.push(key);
    if (result.length >= MAX_FALLBACK_CHAIN) {
      break;
    }
  }
  return result;
}

function isPositiveInteger(value: null | number | undefined) {
  return typeof value === 'number' && Number.isInteger(value) && value > 0;
}

/** 与后端模型类型约束保持一致；基础字段的必填校验仍由表单规则负责。 */
export function validateAiModelFormValues(
  values: AiModelFormValues,
): AiModelFormErrors {
  const errors: AiModelFormErrors = {};
  if (
    values.modelType === 'Embedding' &&
    !isPositiveInteger(values.dimension)
  ) {
    errors.dimension = $t('pages.ai.model.dimensionRequiredEmbedding');
  } else if (
    values.modelType !== 'Embedding' &&
    values.dimension !== null &&
    values.dimension !== undefined
  ) {
    errors.dimension = $t('pages.ai.model.dimensionOnlyEmbedding');
  } else if (
    values.dimension !== null &&
    values.dimension !== undefined &&
    !isPositiveInteger(values.dimension)
  ) {
    errors.dimension = $t('pages.ai.model.dimensionPositiveInteger');
  }

  if (values.modelType === 'Chat') {
    if (
      values.temperature !== null &&
      values.temperature !== undefined &&
      (!Number.isFinite(values.temperature) ||
        values.temperature < 0 ||
        values.temperature > 2)
    ) {
      errors.temperature = $t('pages.ai.model.temperatureRange');
    }
    if (
      values.topP !== null &&
      values.topP !== undefined &&
      (!Number.isFinite(values.topP) || values.topP <= 0 || values.topP > 1)
    ) {
      errors.topP = $t('pages.ai.model.topPRange');
    }
    if (
      values.maxOutputTokens !== null &&
      values.maxOutputTokens !== undefined &&
      !isPositiveInteger(values.maxOutputTokens)
    ) {
      errors.maxOutputTokens = $t('pages.ai.model.maxOutputTokensPositive');
    }
  }
  return errors;
}

/**
 * 是否本地/内网端点（与后端 `AiModelConnection.IsLocalEndpoint` 同口径）：
 * 回环、私网 IP、单标签主机名、`.local`。仅这类端点允许保存时不填密钥；
 * 公网端点缺密钥会在保存前提醒（不阻断，交给用户确认）。
 */
export function isLocalEndpoint(baseUrl?: null | string): boolean {
  const value = (baseUrl ?? '').trim();
  if (!value) {
    return false;
  }
  let host: string;
  try {
    host = new URL(value).hostname.toLowerCase();
  } catch {
    return false;
  }
  if (!host) {
    return false;
  }
  const bareHost =
    host.startsWith('[') && host.endsWith(']') ? host.slice(1, -1) : host;
  if (
    bareHost === 'localhost' ||
    bareHost === '127.0.0.1' ||
    bareHost === '::1'
  ) {
    return true;
  }
  if (bareHost.endsWith('.local')) {
    return true;
  }
  // 单标签主机名（如 http://ollama:11434）通常是内网服务
  if (!bareHost.includes('.') && !bareHost.includes(':')) {
    return true;
  }
  if (/^10\./.test(bareHost) || /^192\.168\./.test(bareHost)) {
    return true;
  }
  if (/^172\.(1[6-9]|2\d|3[01])\./.test(bareHost)) {
    return true;
  }
  // 169.254/16 链路本地；IPv6 ULA(fc00::/7) 与链路本地(fe80::/10)
  return /^169\.254\./.test(bareHost) || /^(fc|fd|fe80)/.test(bareHost);
}
