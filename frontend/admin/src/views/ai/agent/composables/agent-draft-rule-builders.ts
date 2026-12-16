import type {
  AgentDraftTranslate,
  AgentOptionsApi,
} from './agent-draft-context';

/**
 * 数值字段校验：区间以 Schema 为准（缺省回退本地兜底），留空表示不配置（合法）；
 * integer 选项用于提示词版本等必须为整数的字段。
 */
export function numberLimitRule(
  t: AgentDraftTranslate,
  options: AgentOptionsApi,
  path: string[],
  field: string,
  defaults: { max: number; min: number },
  label: string,
  config: { integer?: boolean } = {},
) {
  return {
    validator: async (_rule: unknown, value: null | number) => {
      if (value === null || value === undefined) {
        return;
      }
      const num = Number(value);
      if (Number.isNaN(num)) {
        return;
      }
      const min = options.schemaLimit(path, field, 'minimum', defaults.min);
      const max = options.schemaLimit(path, field, 'maximum', defaults.max);
      if (num < min || num > max) {
        throw new Error(t('pages.ai.agent.numberRange', { label, max, min }));
      }
      if (config.integer && !Number.isInteger(num)) {
        throw new Error(t('pages.ai.agent.numberInteger', { label }));
      }
    },
  };
}

/**
 * 数组字段校验：项数上限与单项长度上限均以 Schema 为准，
 * 避免每个字段各写一份硬编码兜底值。
 */
export function arrayLimitRule(
  t: AgentDraftTranslate,
  options: AgentOptionsApi,
  path: string[],
  field: string,
  defaults: { count: number; length: number },
  label: string,
) {
  return {
    validator: async (_rule: unknown, value: string[]) => {
      const maxItems = options.schemaLimit(
        path,
        field,
        'maxItems',
        defaults.count,
      );
      const maxLength = options.schemaItemLimit(
        path,
        field,
        'maxLength',
        defaults.length,
      );
      if (
        (value?.length ?? 0) > maxItems ||
        value?.some((item) => item.length > maxLength)
      ) {
        throw new Error(
          t('pages.ai.agent.arrayLimit', {
            label,
            count: maxItems,
            length: maxLength,
          }),
        );
      }
    },
  };
}
