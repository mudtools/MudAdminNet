/** 计算图 / 控件图 / 校验项形状校验。 */

import type { RuleNode } from './types.js';

import { collectFormulaDefinitions } from '../formula.js';
import {
  MAX_PATTERN_LENGTH,
  VALIDATE_KEYS,
  VALIDATE_MODES,
  VALIDATE_TRIGGERS,
  VALIDATE_TYPES,
} from './manifest.js';
import { subRulesOf } from './tree.js';
import { validateControl } from './validate-control.js';

/** 公式引用与循环校验（根层字段；布局容器 children 同层展开）。 */
export function validateCalculationGraph(
  nodes: RuleNode[],
  errors: string[],
): void {
  const fields = new Set<string>();
  const collectFields = (items: RuleNode[]) => {
    for (const node of Array.isArray(items) ? items : []) {
      if (!node || typeof node !== 'object') {
        continue;
      }
      if (Array.isArray(node.children)) {
        collectFields(node.children);
      }
      if (typeof node.field === 'string') {
        fields.add(node.field);
      }
    }
  };
  collectFields(nodes);

  const definitions = collectFormulaDefinitions(nodes);
  if (definitions.length === 0) {
    return;
  }
  const byField = new Map(definitions.map((item) => [item.field, item]));
  for (const definition of definitions) {
    for (const reference of definition.references) {
      if (reference === definition.field) {
        errors.push(`字段 ${definition.field} 的公式不能引用自身`);
      } else if (!fields.has(reference)) {
        errors.push(
          `字段 ${definition.field} 的公式引用了不存在的字段 ${reference}`,
        );
      }
    }
  }

  const visiting = new Set<string>();
  const visited = new Set<string>();
  const visit = (field: string) => {
    const definition = byField.get(field);
    if (!definition || visited.has(field)) {
      return;
    }
    if (visiting.has(field)) {
      errors.push(`字段 ${field} 的公式存在循环引用`);
      return;
    }
    visiting.add(field);
    for (const reference of definition.references) {
      visit(reference);
    }
    visiting.delete(field);
    visited.add(field);
  };
  definitions.forEach((definition) => visit(definition.field));
}

/** 联动目标按同一数据作用域校验：布局 children 展开，子表 props.rule 独立成层。 */
export function validateControlGraph(
  nodes: RuleNode[],
  errors: string[],
): void {
  const scopeNodes: RuleNode[] = [];
  const fields = new Set<string>();
  const collectScope = (items: RuleNode[]) => {
    for (const node of Array.isArray(items) ? items : []) {
      if (!node || typeof node !== 'object' || Array.isArray(node)) {
        continue;
      }
      scopeNodes.push(node);
      if (typeof node.field === 'string') {
        fields.add(node.field);
      }
      if (Array.isArray(node.children)) {
        collectScope(node.children);
      }
    }
  };
  collectScope(nodes);
  for (const node of scopeNodes) {
    if (node.control !== undefined) {
      validateControl(
        node.control,
        typeof node.field === 'string' ? node.field : String(node.type ?? ''),
        errors,
        fields,
      );
    }
    const rules = subRulesOf(node);
    if (rules) {
      validateControlGraph(rules, errors);
    }
  }
}

/** 字段校验规则形状校验：与后端 ValidateValidation 同口径，未登记 mode 直接拒绝。 */
export function validateValidateEntry(
  validate: unknown,
  label: string,
  errors: string[],
): void {
  if (!Array.isArray(validate)) {
    errors.push(`字段 ${label} 的 validate 必须是数组`);
    return;
  }
  for (const entry of validate) {
    if (!entry || typeof entry !== 'object' || Array.isArray(entry)) {
      errors.push(`字段 ${label} 的校验规则条目必须是对象`);
      continue;
    }
    for (const key of Object.keys(entry)) {
      if (!VALIDATE_KEYS.includes(key)) {
        errors.push(`字段 ${label} 的校验规则条目包含未允许的键 ${key}`);
      }
    }
    if (
      !['required', 'pattern', 'min', 'max', 'mode'].some((key) => key in entry)
    ) {
      errors.push(`字段 ${label} 的校验规则条目不能为空`);
    }
    if (entry.mode !== undefined && !VALIDATE_MODES.includes(entry.mode)) {
      errors.push(`字段 ${label} 的校验方式不支持：${String(entry.mode)}`);
    }
    if (entry.required !== undefined && typeof entry.required !== 'boolean') {
      errors.push(`字段 ${label} 的 required 必须是布尔值`);
    }
    if (
      entry.message !== undefined &&
      (typeof entry.message !== 'string' || entry.message.length > 256)
    ) {
      errors.push(`字段 ${label} 的校验提示必须是 256 字以内的字符串`);
    }
    if (entry.type !== undefined && !VALIDATE_TYPES.includes(entry.type)) {
      errors.push(`字段 ${label} 的校验类型不支持：${String(entry.type)}`);
    }
    if (entry.trigger !== undefined && !isValidTrigger(entry.trigger)) {
      errors.push(
        `字段 ${label} 的校验触发方式不支持：${String(entry.trigger)}`,
      );
    }
    if (entry.adapter !== undefined && typeof entry.adapter !== 'boolean') {
      errors.push(`字段 ${label} 的校验器适配标记必须是布尔值`);
    }
    if (entry.pattern !== undefined) {
      if (typeof entry.pattern !== 'string') {
        errors.push(`字段 ${label} 的正则必须是字符串`);
      } else if (
        entry.pattern.length === 0 ||
        entry.pattern.length > MAX_PATTERN_LENGTH
      ) {
        errors.push(
          `字段 ${label} 的正则长度必须在 1~${MAX_PATTERN_LENGTH} 之间`,
        );
      } else {
        try {
          new RegExp(entry.pattern);
        } catch {
          errors.push(`字段 ${label} 的正则表达式非法`);
        }
      }
    }
    const min = readNumber(entry, 'min', label, errors);
    const max = readNumber(entry, 'max', label, errors);
    if (min !== undefined && max !== undefined && min > max) {
      errors.push(`字段 ${label} 的校验最小值不能大于最大值`);
    }
  }
}

function readNumber(
  entry: Record<string, unknown>,
  name: string,
  label: string,
  errors: string[],
): number | undefined {
  const value = entry[name];
  if (value === undefined) {
    return undefined;
  }
  if (typeof value !== 'number' || !Number.isFinite(value)) {
    errors.push(`字段 ${label} 的校验 ${name} 必须是数字`);
    return undefined;
  }
  return value;
}

function isValidTrigger(trigger: unknown): boolean {
  if (typeof trigger === 'string') {
    return VALIDATE_TRIGGERS.includes(trigger);
  }
  return (
    Array.isArray(trigger) &&
    trigger.length > 0 &&
    trigger.every(
      (item) => typeof item === 'string' && VALIDATE_TRIGGERS.includes(item),
    )
  );
}
