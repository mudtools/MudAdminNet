/** 声明式联动形状校验：条目仅允许共享词表内的 value/rule/method/condition。 */

import {
  CONTROL_CONDITIONS,
  CONTROL_KEYS,
  CONTROL_METHODS,
  FIELD_PATTERN,
} from './manifest.js';

/**
 * handle/prepend/child 等运行期回调一律报错；目标字段为非空字段名数组，
 * 且必须在同一数据作用域内存在。
 */
export function validateControl(
  control: unknown,
  label: string,
  errors: string[],
  fields: Set<string>,
): void {
  if (!Array.isArray(control)) {
    errors.push(`字段 ${label} 的 control 必须是数组`);
    return;
  }
  for (const entry of control) {
    if (!entry || typeof entry !== 'object' || Array.isArray(entry)) {
      errors.push(`字段 ${label} 的 control 条目必须是对象`);
      continue;
    }
    const record = entry as Record<string, unknown>;
    for (const key of Object.keys(record)) {
      if (!CONTROL_KEYS.includes(key)) {
        errors.push(`字段 ${label} 的 control 条目包含未允许的键 ${key}`);
      }
    }
    if (!Array.isArray(record.rule) || record.rule.length === 0) {
      errors.push(`字段 ${label} 的 control 条目 rule 必须是非空字段数组`);
    } else {
      const targets = new Set<string>();
      for (const target of record.rule) {
        if (typeof target !== 'string' || !FIELD_PATTERN.test(target)) {
          errors.push(`字段 ${label} 的 control 目标字段名非法`);
        } else if (!fields.has(target)) {
          errors.push(
            `字段 ${label} 的 control 目标字段 ${target} 在同层不存在`,
          );
        } else if (target === label) {
          errors.push(`字段 ${label} 的 control 目标不能是源字段自身`);
        } else if (targets.has(target)) {
          errors.push(`字段 ${label} 的 control 目标字段 ${target} 重复`);
        } else {
          targets.add(target);
        }
      }
    }
    if (record.condition === 'empty' || record.condition === 'notEmpty') {
      if (record.value !== undefined) {
        errors.push(`字段 ${label} 的空值联动不需要配置 value`);
      }
    } else if (record.value === undefined) {
      errors.push(`字段 ${label} 的 control 比较条件必须配置 value`);
    } else if (
      ['in', 'notIn'].includes(String(record.condition)) &&
      !Array.isArray(record.value)
    ) {
      errors.push(`字段 ${label} 的 in/notIn 联动 value 必须是数组`);
    } else if (
      !['in', 'notIn'].includes(String(record.condition)) &&
      record.value !== null &&
      typeof record.value === 'object'
    ) {
      errors.push(`字段 ${label} 的比较联动 value 必须是标量`);
    }
    if (
      record.method !== undefined &&
      (typeof record.method !== 'string' ||
        !CONTROL_METHODS.includes(record.method))
    ) {
      errors.push(
        `字段 ${label} 的 control method 不支持：${String(record.method)}`,
      );
    }
    if (
      record.condition !== undefined &&
      (typeof record.condition !== 'string' ||
        !CONTROL_CONDITIONS.includes(record.condition))
    ) {
      errors.push(
        `字段 ${label} 的 control condition 不支持：${String(record.condition)}`,
      );
    }
  }
}
