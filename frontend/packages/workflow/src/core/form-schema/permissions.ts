/** 字段权限：应用（hidden/readonly/required）、解析与提交前剥离 hidden。 */

import type { FieldPermissionMap, FormRuleSchema, RuleNode } from './types.js';

import { mergeRequiredRule } from './normalize.js';
import { cloneJson, isRuleNode, removeByPath, subRulesOf } from './tree.js';

function isRecord(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

/**
 * 应用字段权限（键为 parent.child 路径，与 extractFormFields 一致）：
 * hidden → display=false；readonly → props.disabled=true；required → 追加必填校验。
 * 返回新对象，不修改原始 rule。
 */
export function applyFieldPermissions(
  schema: FormRuleSchema,
  permissions?: FieldPermissionMap | null,
): FormRuleSchema {
  if (!permissions || Object.keys(permissions).length === 0) {
    return schema;
  }
  const cloneNode = (node: RuleNode, parent?: string): RuleNode => {
    if (!node || typeof node !== 'object') {
      return node;
    }
    const next: Record<string, unknown> = { ...node };
    const path =
      typeof node.field === 'string'
        ? parent
          ? `${parent}.${node.field}`
          : node.field
        : undefined;
    if (path) {
      const mode = permissions[path];
      if (mode === 'hidden') {
        next.display = false;
      } else if (mode === 'readonly') {
        next.props = {
          ...(isRecord(node.props) ? node.props : {}),
          disabled: true,
        };
      } else if (mode === 'required') {
        const validate = Array.isArray(node.validate) ? node.validate : [];
        next.validate = mergeRequiredRule(validate, {
          message: `请填写${node.title ?? node.field}`,
          required: true,
        });
      }
    }
    const childParent =
      typeof node.field === 'string' ? (path ?? node.field) : parent;
    if (Array.isArray(node.children)) {
      next.children = node.children.map((child) =>
        isRuleNode(child) ? cloneNode(child, childParent) : child,
      );
    }
    const rules = subRulesOf(node);
    if (rules) {
      next.props = {
        ...(isRecord(node.props) ? node.props : {}),
        rule: rules.map((child) =>
          isRuleNode(child) ? cloneNode(child, childParent) : child,
        ),
      };
    }
    return next as RuleNode;
  };
  return {
    ...schema,
    rule: (schema.rule ?? []).map((node) =>
      isRuleNode(node) ? cloneNode(node) : node,
    ),
  };
}

/** 字段权限既可能是对象，也可能是后端透传的 JSON 字符串。 */
export function parseFieldPermissions(
  raw?: FieldPermissionMap | null | string,
): FieldPermissionMap | undefined {
  if (!raw) return undefined;
  let source: unknown = raw;
  if (typeof raw === 'string') {
    const text = raw.trim();
    if (!text) return undefined;
    try {
      source = JSON.parse(text);
    } catch {
      return undefined;
    }
  }
  if (!isRecord(source)) return undefined;
  const result: FieldPermissionMap = {};
  for (const [key, value] of Object.entries(source)) {
    if (typeof value === 'string' && value.trim()) {
      result[key.trim()] = value.trim();
    }
  }
  return Object.keys(result).length > 0 ? result : undefined;
}

/**
 * 从提交数据中剥离 hidden 字段（前端第一道，后端仍会再剥离）。
 * 键为 parent.child 路径；子表单数组按行剥离，不消耗路径段。
 */
export function stripHiddenFields(
  data: Record<string, unknown>,
  permissions?: FieldPermissionMap | null,
): Record<string, unknown> {
  if (!permissions) {
    return data;
  }
  const result = cloneJson(data ?? {});
  for (const [path, mode] of Object.entries(permissions)) {
    if (mode === 'hidden') {
      removeByPath(result, path.split('.'), 0);
    }
  }
  return result;
}
