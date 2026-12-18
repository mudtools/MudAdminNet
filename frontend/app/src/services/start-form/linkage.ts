/** 声明式联动求值：同层字段互不影响，只在当前作用域内生效。 */

import type { RuleNode } from '@mud/workflow/core';

import type { StartFormLinkageState, StartFormNode } from './types.js';

export function isEmptyValue(value: unknown): boolean {
  if (value === null || value === undefined) return true;
  if (typeof value === 'string') return value.trim().length === 0;
  if (Array.isArray(value)) return value.length === 0;
  return false;
}

function isRecord(value: unknown): value is RuleNode {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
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

/**
 * method 缺省按显隐切换处理（条件不满足即隐藏）。
 */
export function evaluateLinkage(
  nodes: StartFormNode[],
  scopeData: unknown,
): Record<string, StartFormLinkageState> {
  const result: Record<string, StartFormLinkageState> = {};
  const source = isRecord(scopeData) ? scopeData : {};
  for (const node of nodes) {
    if (!node.field || node.controlRules.length === 0) continue;
    const actual = source[node.field];
    for (const rule of node.controlRules) {
      const matched = matchCondition(rule.condition, actual, rule.value);
      for (const target of rule.targets) {
        const state = result[target] ?? {};
        if (rule.method === 'display') state.hidden = !matched;
        else if (rule.method === 'disabled') state.disabled = matched;
        else state.required = matched;
        result[target] = state;
      }
    }
  }
  return result;
}
