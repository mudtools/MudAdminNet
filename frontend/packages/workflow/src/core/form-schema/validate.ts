/** 表单包装校验入口与字段校验求值（pattern/min/max 口径与后端一致）。 */

import type { FormRuleSchema } from './types.js';

import { stringifyFormRule } from './envelope.js';
import { ENGINE, MAX_BYTES, SCHEMA_VERSION } from './manifest.js';
import {
  validateCalculationGraph,
  validateControlGraph,
} from './validate-graph.js';
import { validateNodes } from './validate-nodes.js';

/** 校验包装结构，返回错误文案列表（空数组表示通过）。 */
export function validateFormRule(schema: FormRuleSchema): string[] {
  const errors: string[] = [];
  if (schema.schemaVersion !== SCHEMA_VERSION) {
    errors.push(`表单内容 schemaVersion 必须为 ${SCHEMA_VERSION}`);
  }
  if (schema.engine !== ENGINE) {
    errors.push(`表单内容 engine 必须为 ${ENGINE}`);
  }
  if (!Array.isArray(schema.rule)) {
    errors.push('表单内容 rule 必须是数组');
    return errors;
  }
  if (new Blob([stringifyFormRule(schema)]).size > MAX_BYTES) {
    errors.push(`表单内容超过 ${MAX_BYTES / 1024}KB 限制`);
  }
  let count = 0;
  validateNodes(
    schema.rule,
    1,
    errors,
    () => count,
    () => count++,
  );
  validateCalculationGraph(schema.rule, errors);
  validateControlGraph(schema.rule, errors);
  return errors;
}

/**
 * 字段校验规则求值：pattern 只作用于文本；min/max 对数字按数值、文本按长度、数组按元素数；
 * 空值跳过（必填由 required 处理）。用于双端共享用例集对照，运行期仍由 form-create 校验。
 */
export function evaluateValidation(
  validate: unknown,
  value: unknown,
): { message?: string; valid: boolean } {
  if (!Array.isArray(validate) || isEmptyValidationValue(value)) {
    return { valid: true };
  }
  for (const entry of validate) {
    if (!entry || typeof entry !== 'object' || Array.isArray(entry)) {
      continue;
    }
    const message =
      typeof entry.message === 'string' && entry.message.trim()
        ? entry.message
        : undefined;
    if (typeof entry.pattern === 'string' && typeof value === 'string') {
      let matched = true;
      try {
        matched = new RegExp(entry.pattern).test(value);
      } catch {
        // 非法正则在保存期已被拒绝，运行期不做二次拦截
      }
      if (!matched) {
        return { valid: false, message: message ?? '格式不正确' };
      }
    }
    const measure = measureValidationValue(value);
    if (measure === undefined) {
      continue;
    }
    if (typeof entry.min === 'number' && measure < entry.min) {
      return { valid: false, message: message ?? `不能小于 ${entry.min}` };
    }
    if (typeof entry.max === 'number' && measure > entry.max) {
      return { valid: false, message: message ?? `不能大于 ${entry.max}` };
    }
  }
  return { valid: true };
}

function isEmptyValidationValue(value: unknown): boolean {
  if (value === null || value === undefined) {
    return true;
  }
  if (typeof value === 'string') {
    return value.trim().length === 0;
  }
  return Array.isArray(value) && value.length === 0;
}

function measureValidationValue(value: unknown): number | undefined {
  if (typeof value === 'number') {
    return Number.isFinite(value) ? value : undefined;
  }
  if (typeof value === 'string') {
    return value.length > 0 ? value.length : undefined;
  }
  if (Array.isArray(value)) {
    return value.length > 0 ? value.length : undefined;
  }
  return undefined;
}
