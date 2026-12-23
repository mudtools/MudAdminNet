/** 运行期值校验：必填、格式与数值区间，隐藏字段不参与。 */

import type { StartFormLinkageState, StartFormNode } from './types.js';

import { $t as t } from '@/locales';
import { readPath } from '@mud/workflow/core';

import { evaluateLinkage, isEmptyValue } from './linkage.js';

function measureValue(value: unknown): number | undefined {
  if (typeof value === 'number')
    return Number.isFinite(value) ? value : undefined;
  if (typeof value === 'string')
    return value.length > 0 ? value.length : undefined;
  if (Array.isArray(value)) return value.length > 0 ? value.length : undefined;
  return undefined;
}

function validateLeaf(
  node: StartFormNode,
  value: unknown,
  linkage: StartFormLinkageState | undefined,
): string {
  const required = node.required || linkage?.required === true;
  if (required && isEmptyValue(value)) {
    return (
      node.validate.find((item) => item.required && item.message)?.message ??
      t('pages.app.start.validation.required', { title: node.title })
    );
  }
  if (isEmptyValue(value)) return '';
  for (const rule of node.validate) {
    if (rule.pattern && typeof value === 'string') {
      let matched = true;
      try {
        matched = new RegExp(rule.pattern).test(value);
      } catch {
        // 非法正则在保存期已被拒绝，运行期不做二次拦截
      }
      if (!matched)
        return rule.message ?? t('pages.app.start.validation.format');
    }
    const measure = measureValue(value);
    if (measure === undefined) continue;
    if (rule.min !== undefined && measure < rule.min) {
      return (
        rule.message ?? t('pages.app.start.validation.min', { min: rule.min })
      );
    }
    if (rule.max !== undefined && measure > rule.max) {
      return (
        rule.message ?? t('pages.app.start.validation.max', { max: rule.max })
      );
    }
  }
  return '';
}

/**
 * 整表校验：返回以完整路径为键的错误文案（空对象表示通过）。
 * 隐藏字段（字段权限或联动隐藏）不参与校验。
 */
export function validateStartForm(
  nodes: StartFormNode[],
  data: Record<string, unknown>,
): Record<string, string> {
  const errors: Record<string, string> = {};
  walkValidate(nodes, data, '', errors);
  return errors;
}

function walkValidate(
  nodes: StartFormNode[],
  scopeData: unknown,
  basePath: string,
  errors: Record<string, string>,
): void {
  const linkage = evaluateLinkage(nodes, scopeData);
  for (const node of nodes) {
    if (node.kind === 'display' || !node.field) continue;
    const path = basePath ? `${basePath}.${node.field}` : node.field;
    if (node.hidden || linkage[node.field]?.hidden) continue;
    if (node.kind === 'container') {
      walkValidate(
        node.children ?? [],
        readPath(scopeData, node.field),
        path,
        errors,
      );
      continue;
    }
    if (node.kind === 'rows') {
      const rows = readPath(scopeData, node.field);
      if (!Array.isArray(rows)) continue;
      rows.forEach((row, index) => {
        walkValidate(node.children ?? [], row, `${path}.${index}`, errors);
      });
      continue;
    }
    if (node.control === 'unsupported') continue;
    const message = validateLeaf(
      node,
      readPath(scopeData, node.field),
      linkage[node.field],
    );
    if (message) errors[path] = message;
  }
}

/**
 * 收集当前可见且移动端无法渲染的字段标题，用于显式提示而不是静默丢字段。
 * 与校验同口径：字段权限隐藏与联动隐藏（含容器/明细行作用域）都不收集。
 */
export function collectUnsupportedFields(
  nodes: StartFormNode[],
  scopeData?: Record<string, unknown>,
): string[] {
  const result: string[] = [];
  const linkage = evaluateLinkage(nodes, scopeData);
  for (const node of nodes) {
    if (node.kind === 'display') continue;
    if (node.hidden || linkage[node.field ?? '']?.hidden) continue;
    if (node.kind === 'container' || node.kind === 'rows') {
      const value = node.field ? readPath(scopeData, node.field) : scopeData;
      if (node.kind === 'rows') {
        if (!Array.isArray(value)) continue;
        for (const row of value) {
          result.push(...collectUnsupportedFields(node.children ?? [], row));
        }
      } else {
        result.push(
          ...collectUnsupportedFields(
            node.children ?? [],
            (value ?? {}) as Record<string, unknown>,
          ),
        );
      }
      continue;
    }
    if (node.control === 'unsupported') {
      result.push(
        t('pages.app.start.unsupported.item', {
          reason:
            node.unsupportedReason ?? t('pages.app.start.unsupported.fallback'),
          title: node.title,
        }),
      );
    }
  }
  return result;
}
