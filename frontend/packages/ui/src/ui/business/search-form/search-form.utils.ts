import type { FormatDate } from '@mud/foundation';

import type { SearchField, SearchValues } from './search-form.types';

import { toDayRangeParam } from '@mud/foundation';

/** 按字段声明生成初始模型（未声明 defaultValue 的字段为 undefined） */
export function createSearchModel(fields: SearchField[]) {
  const model: Record<string, any> = {};
  for (const field of fields) {
    model[field.name] = field.defaultValue;
  }
  return model;
}

/** 按字段声明同步模型：补齐新增字段、移除已删除字段 */
export function syncSearchModel(
  model: Record<string, any>,
  fields: SearchField[],
) {
  const names = new Set(fields.map((field) => field.name));
  for (const key of Object.keys(model)) {
    if (!names.has(key)) {
      Reflect.deleteProperty(model, key);
    }
  }
  for (const field of fields) {
    if (!(field.name in model)) {
      model[field.name] = field.defaultValue;
    }
  }
}

/** 读取查询值：dayRange 字段转换为 params.beginTime/endTime */
export function buildSearchValues(
  fields: SearchField[],
  model: Record<string, any>,
): SearchValues {
  const values: SearchValues = { ...model };
  for (const field of fields) {
    if (field.transform === 'dayRange') {
      const range = values[field.name];
      Reflect.deleteProperty(values, field.name);
      if (Array.isArray(range) && range.length >= 2) {
        const existingParams = values.params;
        const baseParams: Record<string, unknown> =
          typeof existingParams === 'object' && existingParams !== null
            ? existingParams
            : {};
        // 多个 dayRange 字段共享 params 时合并，避免后者整体覆盖前者
        values.params = {
          ...baseParams,
          ...toDayRangeParam([range[0], range[1]] as unknown as [
            FormatDate,
            FormatDate,
          ]),
        };
      }
    }
  }
  return values;
}

/** 将模型重置为字段默认值 */
export function resetSearchModel(
  model: Record<string, any>,
  fields: SearchField[],
) {
  for (const field of fields) {
    model[field.name] = field.defaultValue;
  }
}
