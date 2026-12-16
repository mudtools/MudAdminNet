import type { AntdFormRules } from '@/types/form';

import { createAiModelFormValues, validateAiModelFormValues } from '../model';

export type ModelDrawerFormData = ReturnType<typeof createAiModelFormValues>;

type Translate = (
  key: string,
  params?: Record<string, number | string>,
) => string;

/** 可选文本的最大长度规则：与后端列长度一致，避免超长值到数据库层才报错 */
export function maxLengthRule(max: number, message: string) {
  return {
    validator: async (_rule: unknown, value: unknown) => {
      if (typeof value === 'string' && value.trim().length > max) {
        throw new Error(message);
      }
    },
  };
}

/** 推理档位选项（与后端 AiReasoningEfforts 稳定码一致） */
export function reasoningEffortOptions(t: Translate) {
  return [
    { label: t('pages.ai.model.reasoningEffortNone'), value: 'none' },
    { label: t('pages.ai.model.reasoningEffortLow'), value: 'low' },
    { label: t('pages.ai.model.reasoningEffortMedium'), value: 'medium' },
    { label: t('pages.ai.model.reasoningEffortHigh'), value: 'high' },
    {
      label: t('pages.ai.model.reasoningEffortExtraHigh'),
      value: 'extra_high',
    },
  ];
}

/** 思考输出选项（与后端 AiReasoningOutputs 稳定码一致） */
export function reasoningOutputOptions(t: Translate) {
  return [
    { label: t('pages.ai.model.reasoningOutputNone'), value: 'none' },
    { label: t('pages.ai.model.reasoningOutputSummary'), value: 'summary' },
    { label: t('pages.ai.model.reasoningOutputFull'), value: 'full' },
  ];
}

export function createModelFormRules(
  t: Translate,
  getForm: () => ModelDrawerFormData,
): AntdFormRules<ModelDrawerFormData> {
  const crossField = (
    pick: (value: ModelDrawerFormData) => null | string | undefined,
  ) => ({
    validator: async () => {
      const error = pick(getForm());
      if (error) throw new Error(error);
    },
  });

  return {
    baseUrl: [
      { required: true, message: t('ui.formRules.required') },
      {
        validator: async (_rule, value) => {
          if (!value) {
            return;
          }
          if (String(value).trim().length > 255) {
            throw new Error(t('pages.ai.model.baseUrlTooLong'));
          }
          if (!/^https?:\/\/\S+/.test(value)) {
            throw new Error(t('pages.ai.model.baseUrlInvalid'));
          }
        },
      },
    ],
    displayName: [maxLengthRule(100, t('pages.ai.model.displayNameTooLong'))],
    dimension: [
      crossField((value) => validateAiModelFormValues(value).dimension),
    ],
    maxOutputTokens: [
      crossField((value) => validateAiModelFormValues(value).maxOutputTokens),
    ],
    modelKey: [
      { required: true, message: t('ui.formRules.required') },
      {
        validator: async (_rule, value) => {
          if (!value) {
            return;
          }
          // 字符集不设限（可直接用上游模型名），只拦超长；
          // 空白/控制字符由后端 ValidateModelKey 兜底。
          if (String(value).trim().length > 50) {
            throw new Error(t('pages.ai.model.modelKeyTooLong'));
          }
        },
      },
    ],
    modelName: [
      { required: true, message: t('ui.formRules.required') },
      maxLengthRule(100, t('pages.ai.model.modelNameTooLong')),
    ],
    provider: [maxLengthRule(50, t('pages.ai.model.providerTooLong'))],
    remark: [maxLengthRule(500, t('pages.ai.model.remarkTooLong'))],
    systemPrompt: [
      maxLengthRule(2000, t('pages.ai.model.systemPromptTooLong')),
    ],
    temperature: [
      crossField((value) => validateAiModelFormValues(value).temperature),
    ],
    topP: [crossField((value) => validateAiModelFormValues(value).topP)],
  };
}
