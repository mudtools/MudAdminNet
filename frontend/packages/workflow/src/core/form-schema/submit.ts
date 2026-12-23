/**
 * 提交前数据整备单一真源：字段权限隐藏 → 联动隐藏（含容器/行作用域）→ 公式回填 → 再按联动与权限剥离。
 * PC 表单办理与移动端发起的提交口径都经由本函数，避免两端各写一套编排。
 */

import type { FieldPermissionMap } from './types.js';

import { applyFormulaValues } from '../formula.js';
import { evaluateLinkage } from './linkage.js';
import { stripHiddenFields } from './permissions.js';
import { cloneJson, isRuleNode } from './tree.js';

export interface StripSubmitFormDataOptions {
  permissions?: FieldPermissionMap | null;
  /** 包装后的 form-create rule 数组 */
  rule?: unknown;
}

type RuleNode = Record<string, any>;

/** 同层作用域规则：布局容器 children 属于同一层，子表/子表单 props.rule 是独立作用域。 */
function flattenScopeRules(rules: unknown[]): RuleNode[] {
  const result: RuleNode[] = [];
  for (const raw of rules) {
    if (!isRuleNode(raw)) continue;
    result.push(raw);
    if (Array.isArray(raw.children)) {
      result.push(...flattenScopeRules(raw.children));
    }
  }
  return result;
}

function subScopeRules(node: RuleNode): RuleNode[] | undefined {
  const sub = node?.props?.rule;
  return Array.isArray(sub) ? sub : undefined;
}

/** 递归剥离联动隐藏字段：数组视为明细行，对象视为子表单容器。 */
function stripLinkageHiddenScope(scopeData: unknown, rules: RuleNode[]): void {
  if (!isRuleNode(scopeData)) return;
  const flat = flattenScopeRules(rules);
  const linkage = evaluateLinkage(flat, scopeData);
  for (const [field, state] of Object.entries(linkage)) {
    if (state.hidden) {
      Reflect.deleteProperty(scopeData, field);
    }
  }
  for (const node of flat) {
    if (typeof node.field !== 'string' || !node.field) continue;
    const sub = subScopeRules(node);
    if (!sub || sub.length === 0) continue;
    const value = scopeData[node.field];
    if (Array.isArray(value)) {
      for (const row of value) stripLinkageHiddenScope(row, sub);
    } else if (isRuleNode(value)) {
      stripLinkageHiddenScope(value, sub);
    }
  }
}

export function stripSubmitFormData(
  data: Record<string, any>,
  options: StripSubmitFormDataOptions = {},
): Record<string, any> {
  const { permissions, rule } = options;
  const rules = Array.isArray(rule) ? rule : undefined;

  let result: Record<string, any> = cloneJson(data ?? {});
  if (permissions) {
    result = stripHiddenFields(result, permissions);
  }
  if (rules && rules.length > 0) {
    stripLinkageHiddenScope(result, rules);
    const formula = applyFormulaValues(rules, result);
    if (formula.changed) {
      result = { ...result, ...formula.values };
    }
    // 公式只认静态 display/hidden，可能给联动隐藏字段算出值；回填后再剥一次，防止隐藏字段复活。
    stripLinkageHiddenScope(result, rules);
  }
  if (permissions) {
    result = stripHiddenFields(result, permissions);
  }
  return result;
}
