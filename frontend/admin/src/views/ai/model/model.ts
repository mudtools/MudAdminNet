import type { AiModel, AiModelType } from '@/api/ai/model/model';

export const AI_MODEL_TYPE_OPTIONS: { label: string; value: AiModelType }[] = [
  { label: 'Chat（对话）', value: 'Chat' },
  { label: 'Embedding（向量）', value: 'Embedding' },
  { label: 'Rerank（重排）', value: 'Rerank' },
];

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
    dailyQuota: 0,
    dimension: null,
    displayName: '',
    fallbackModelKey: null,
    id: undefined,
    isDefault: 'N',
    maxContextMessages: 0,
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
      fallbackModelKey: values.fallbackModelKey ?? null,
      reasoningEffort: values.reasoningEffort ?? null,
      reasoningOutput: values.reasoningOutput ?? null,
    };
  }
  return {
    ...values,
    modelType,
    fallbackModelKey: null,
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
    errors.dimension = 'Embedding 模型必须填写正整数维度';
  } else if (
    values.dimension !== null &&
    values.dimension !== undefined &&
    !isPositiveInteger(values.dimension)
  ) {
    errors.dimension = '维度必须为正整数';
  }

  if (values.modelType === 'Chat') {
    if (
      values.temperature !== null &&
      values.temperature !== undefined &&
      (!Number.isFinite(values.temperature) ||
        values.temperature < 0 ||
        values.temperature > 2)
    ) {
      errors.temperature = '温度必须在 0 到 2 之间';
    }
    if (
      values.topP !== null &&
      values.topP !== undefined &&
      (!Number.isFinite(values.topP) || values.topP <= 0 || values.topP > 1)
    ) {
      errors.topP = 'TopP 必须大于 0 且不超过 1';
    }
    if (
      values.maxOutputTokens !== null &&
      values.maxOutputTokens !== undefined &&
      !isPositiveInteger(values.maxOutputTokens)
    ) {
      errors.maxOutputTokens = '最大输出 token 必须为正整数';
    }
  }
  return errors;
}
