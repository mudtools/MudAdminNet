import type { AiModel, AiModelType } from '@/api/ai/model/model';

import { $t } from '@/locales';

export const AI_MODEL_TYPE_OPTIONS: { label: string; value: AiModelType }[] = [
  { label: 'pages.ai.model.typeChat', value: 'Chat' },
  { label: 'pages.ai.model.typeEmbedding', value: 'Embedding' },
  { label: 'pages.ai.model.typeRerank', value: 'Rerank' },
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
    errors.dimension = $t('pages.ai.model.dimensionRequiredEmbedding');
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
