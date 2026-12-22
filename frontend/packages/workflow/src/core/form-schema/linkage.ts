/**
 * 声明式联动求值：同层字段互不影响，只在当前作用域内生效。
 * 输入同时兼容移动端节点形态（controlRules）与原始 rule 节点形态（control）。
 */

import {
  CONTROL_CONDITIONS,
  CONTROL_METHODS,
  FIELD_PATTERN,
} from './manifest.js';
import { isRuleNode } from './tree.js';

export interface FormControlRule {
  condition: string;
  method: 'disabled' | 'display' | 'required';
  targets: string[];
  value?: unknown;
}

export interface FormLinkageState {
  disabled?: boolean;
  hidden?: boolean;
  required?: boolean;
}

export interface FormLinkageNode {
  control?: unknown;
  controlRules?: readonly FormControlRule[];
  field?: string;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

export function isEmptyValue(value: unknown): boolean {
  if (value === null || value === undefined) return true;
  if (typeof value === 'string') return value.trim().length === 0;
  if (Array.isArray(value)) return value.length === 0;
  return false;
}

export function matchCondition(
  condition: string,
  actual: unknown,
  expected: unknown,
): boolean {
  if (condition === 'empty') return isEmptyValue(actual);
  if (condition === 'notEmpty') return !isEmptyValue(actual);
  if (condition === 'in' || condition === 'notIn') {
    const list = Array.isArray(expected) ? expected : [expected];
    const hit = list.some((item) => String(item) === String(actual));
    return condition === 'in' ? hit : !hit;
  }
  if (condition === '==' || condition === '!=') {
    const equal = String(actual ?? '') === String(expected ?? '');
    return condition === '==' ? equal : !equal;
  }
  const left = Number(actual);
  const right = Number(expected);
  if (!Number.isFinite(left) || !Number.isFinite(right)) return false;
  switch (condition) {
    case '<':
      return left < right;
    case '<=':
      return left <= right;
    case '>':
      return left > right;
    case '>=':
      return left >= right;
    default:
      return false;
  }
}

/** 归一化原始 rule.control：[{ condition, method, rule: targets, value }]。 */
function normalizeRawControl(raw: unknown): FormControlRule[] {
  if (!Array.isArray(raw)) return [];
  const result: FormControlRule[] = [];
  for (const entry of raw) {
    if (!isRuleNode(entry)) continue;
    const targets = Array.isArray(entry.rule)
      ? entry.rule.filter(
          (item): item is string =>
            typeof item === 'string' && FIELD_PATTERN.test(item),
        )
      : [];
    if (targets.length === 0) continue;
    const condition =
      typeof entry.condition === 'string' ? entry.condition.trim() : '';
    if (!CONTROL_CONDITIONS.includes(condition)) continue;
    const rawMethod =
      typeof entry.method === 'string' ? entry.method.trim() : '';
    if (rawMethod && !CONTROL_METHODS.includes(rawMethod)) continue;
    const method = (rawMethod || 'display') as FormControlRule['method'];
    result.push({
      condition,
      method,
      targets,
      ...(entry.value === undefined ? {} : { value: entry.value }),
    });
  }
  return result;
}

function controlRulesOf(node: FormLinkageNode): readonly FormControlRule[] {
  if (Array.isArray(node.controlRules)) return node.controlRules;
  if (Array.isArray(node.control)) return normalizeRawControl(node.control);
  return [];
}

/**
 * method 缺省按显隐切换处理（条件不满足即隐藏）。
 */
export function evaluateLinkage(
  nodes: readonly FormLinkageNode[],
  scopeData: unknown,
): Record<string, FormLinkageState> {
  const result: Record<string, FormLinkageState> = {};
  const source = isRecord(scopeData) ? scopeData : {};
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!isRecord(node) || typeof node.field !== 'string' || !node.field) {
      continue;
    }
    const rules = controlRulesOf(node as FormLinkageNode);
    if (rules.length === 0) continue;
    const actual = source[node.field];
    for (const rule of rules) {
      if (!rule || !Array.isArray(rule.targets)) continue;
      const matched = matchCondition(rule.condition, actual, rule.value);
      for (const target of rule.targets) {
        if (typeof target !== 'string' || !target) continue;
        const state = result[target] ?? (result[target] = {});
        if (rule.method === 'display') state.hidden = !matched;
        else if (rule.method === 'disabled') state.disabled = matched;
        else if (rule.method === 'required') state.required = matched;
      }
    }
  }
  return result;
}
