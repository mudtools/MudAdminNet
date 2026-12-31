import type { DeepPartial } from '@mud/foundation';

import type {
  CustomPreferencesField,
  CustomPreferencesRecord,
  PreferencesExtension,
} from './types';

function resolveNumericConstraint(value: unknown) {
  return typeof value === 'number' && Number.isFinite(value)
    ? value
    : undefined;
}

function isAlmostInteger(value: number, epsilon = Number.EPSILON * 10) {
  return Math.abs(value - Math.round(value)) < epsilon;
}

/** 按字段组件类型校验单个自定义偏好值（数值范围/步长、选项集合、布尔与字符串）。 */
export function isValidCustomPreferenceValue(
  field: CustomPreferencesField,
  value: unknown,
): boolean {
  switch (field.component) {
    case 'number': {
      if (typeof value !== 'number' || !Number.isFinite(value)) {
        return false;
      }

      const max = resolveNumericConstraint(field.componentProps?.max);
      const min = resolveNumericConstraint(field.componentProps?.min);
      const step = resolveNumericConstraint(field.componentProps?.step);

      if (min !== undefined && value < min) {
        return false;
      }
      if (max !== undefined && value > max) {
        return false;
      }
      if (step !== undefined) {
        if (step <= 0) {
          return false;
        }
        const stepBase = min ?? 0;
        const stepCount = (value - stepBase) / step;
        if (!isAlmostInteger(stepCount)) {
          return false;
        }
      }
      return true;
    }
    case 'select': {
      return (
        typeof value === 'string' &&
        field.options.some((option) => option.value === value)
      );
    }
    case 'switch': {
      return typeof value === 'boolean';
    }
    default: {
      return typeof value === 'string';
    }
  }
}

/** 扩展字段默认值集合：只声明不落库，初始化与重置时作为基准。 */
export function resolveCustomPreferencesDefaults(
  extension: null | PreferencesExtension<CustomPreferencesRecord>,
): CustomPreferencesRecord {
  if (!extension) {
    return {};
  }
  const result: CustomPreferencesRecord = {};
  for (const field of extension.fields) {
    result[field.key] = field.defaultValue;
  }
  return result;
}

/** 过滤未知/非法自定义偏好值，只保留声明字段且通过校验的项。 */
export function sanitizeCustomPreferences(
  extension: null | PreferencesExtension<CustomPreferencesRecord>,
  updates: DeepPartial<CustomPreferencesRecord>,
): CustomPreferencesRecord {
  if (!extension) {
    return {};
  }
  const result: CustomPreferencesRecord = {};
  const record = updates as Record<string, unknown>;
  for (const field of extension.fields) {
    const value = record[field.key];
    if (value !== undefined && isValidCustomPreferenceValue(field, value)) {
      result[field.key] = value as CustomPreferencesRecord[string];
    }
  }
  return result;
}
