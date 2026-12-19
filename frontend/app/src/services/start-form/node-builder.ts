/** 节点树构建：布局拍平、容器层级、展示型控件与字段权限应用。 */

import type { FieldPermissionMap, RuleNode } from '@mud/workflow/core';

import type {
  StartFormControlRule,
  StartFormNode,
  StartFormSchema,
  StartFormValidateRule,
} from './types.js';

import { $t as t } from '@/locales';
import {
  CONTROL_CONDITIONS,
  CONTROL_METHODS,
  FIELD_PATTERN,
  SUBFORM_TYPES,
} from '@mud/workflow/core';

import { resolveControl } from './control-resolver.js';

/** 分组（对象）容器：子规则在 props.rule。 */
const ROWS_TYPES = new Set(['group']);
/** 布局容器：只承载 children，渲染时拍平。 */
const LAYOUT_TYPES = new Set([
  'card',
  'col',
  'collapse',
  'fcRow',
  'fcTable',
  'space',
  'tabs',
]);
const DISPLAY_TYPES = new Set(['aAlert', 'aDivider', 'fcTitle']);

function isRecord(value: unknown): value is RuleNode {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

function textOf(value: unknown): string {
  return typeof value === 'string' ? value.trim() : '';
}

function boolOf(value: unknown): boolean {
  return value === true;
}

function numberOf(value: unknown): number | undefined {
  return typeof value === 'number' && Number.isFinite(value)
    ? value
    : undefined;
}

function propsOf(node: RuleNode): RuleNode {
  return isRecord(node.props) ? node.props : {};
}

/** 收集展示型控件的纯文本（不解析 HTML）。 */
function flattenText(value: unknown, depth = 0): string {
  if (depth > 4) return '';
  if (typeof value === 'string') return value.trim();
  if (typeof value === 'number' || typeof value === 'boolean') {
    return String(value);
  }
  if (Array.isArray(value)) {
    return value
      .map((item) => flattenText(item, depth + 1))
      .filter(Boolean)
      .join('');
  }
  if (isRecord(value)) {
    const parts = [
      flattenText(value.title, depth + 1),
      flattenText(value.value, depth + 1),
      flattenText(value.content, depth + 1),
    ].filter(Boolean);
    return parts.join(' ');
  }
  return '';
}

function normalizeValidate(raw: unknown): StartFormValidateRule[] {
  if (!Array.isArray(raw)) return [];
  const result: StartFormValidateRule[] = [];
  for (const entry of raw) {
    if (!isRecord(entry)) continue;
    if (entry.mode === 'notRequired') continue;
    const required = entry.required === true || entry.mode === 'required';
    const pattern = typeof entry.pattern === 'string' ? entry.pattern : '';
    const min = numberOf(entry.min);
    const max = numberOf(entry.max);
    const message = textOf(entry.message);
    if (!required && !pattern && min === undefined && max === undefined) {
      continue;
    }
    result.push({
      required,
      ...(pattern ? { pattern } : {}),
      ...(min === undefined ? {} : { min }),
      ...(max === undefined ? {} : { max }),
      ...(message ? { message } : {}),
    });
  }
  return result;
}

function normalizeControlRules(raw: unknown): StartFormControlRule[] {
  if (!Array.isArray(raw)) return [];
  const result: StartFormControlRule[] = [];
  for (const entry of raw) {
    if (!isRecord(entry)) continue;
    const targets = Array.isArray(entry.rule)
      ? entry.rule.filter(
          (item): item is string =>
            typeof item === 'string' && FIELD_PATTERN.test(item),
        )
      : [];
    if (targets.length === 0) continue;
    const condition = textOf(entry.condition);
    if (!CONTROL_CONDITIONS.includes(condition)) continue;
    const method = textOf(entry.method);
    if (method && !CONTROL_METHODS.includes(method)) continue;
    result.push({
      condition,
      method: (method || 'display') as StartFormControlRule['method'],
      targets,
      ...(entry.value === undefined ? {} : { value: entry.value }),
    });
  }
  return result;
}

interface BuildContext {
  keyPrefix: string;
  parentPath: string;
  permissions?: FieldPermissionMap;
}

function subRulesOf(node: RuleNode): RuleNode[] | undefined {
  const rules = propsOf(node).rule;
  return Array.isArray(rules) ? rules.filter(isRecord) : undefined;
}

function childRulesOf(node: RuleNode): RuleNode[] | undefined {
  const children = node.children;
  return Array.isArray(children) ? children.filter(isRecord) : undefined;
}

/** 把 rule 归一化成可递归渲染的节点树；布局容器在当前层拍平。 */
export function buildStartFormNodes(
  schema: StartFormSchema,
  permissions?: FieldPermissionMap,
): StartFormNode[] {
  return buildNodes(schema.rule, {
    keyPrefix: 'root',
    parentPath: '',
    ...(permissions ? { permissions } : {}),
  });
}

function buildNodes(rules: unknown[], context: BuildContext): StartFormNode[] {
  const result: StartFormNode[] = [];
  rules.forEach((raw, index) => {
    if (!isRecord(raw)) return;
    const type = textOf(raw.type);
    const field =
      typeof raw.field === 'string' && raw.field.trim() ? raw.field : undefined;
    const path = field
      ? context.parentPath
        ? `${context.parentPath}.${field}`
        : field
      : context.parentPath;
    const key = field ? path : `${context.keyPrefix}-${index}`;
    const props = propsOf(raw);
    const permission = field ? context.permissions?.[path] : undefined;
    const hidden =
      raw.display === false || raw.hidden === true || permission === 'hidden';
    const disabled = boolOf(props.disabled) || permission === 'readonly';
    const validate = normalizeValidate(raw.validate);
    const required =
      permission === 'required' || validate.some((item) => item.required);
    const title = textOf(raw.title) || field || type;
    const subRules = subRulesOf(raw);
    const childRules = childRulesOf(raw);

    // 布局容器与带对象子节点的 div：拍平到当前层
    if (
      LAYOUT_TYPES.has(type) ||
      (!type && childRules) ||
      (type === 'div' && childRules && childRules.length > 0)
    ) {
      result.push(
        ...buildNodes(childRules ?? [], {
          ...context,
          keyPrefix: key,
          parentPath: path,
        }),
      );
      return;
    }

    if (ROWS_TYPES.has(type) || SUBFORM_TYPES.has(type)) {
      const children = buildNodes(subRules ?? [], {
        ...context,
        keyPrefix: key,
        parentPath: path,
      });
      result.push({
        accept: '',
        children,
        control: 'text',
        controlRules: [],
        disabled,
        hidden,
        info: textOf(raw.info),
        key,
        kind: ROWS_TYPES.has(type) ? 'rows' : 'container',
        multiple: ROWS_TYPES.has(type),
        options: [],
        path,
        placeholder: '',
        required: false,
        title,
        type,
        validate: [],
        ...(field ? { field } : {}),
      });
      return;
    }

    if (DISPLAY_TYPES.has(type) || type === 'div') {
      const text =
        type === 'aAlert'
          ? textOf(props.title) || title || flattenText(raw.children)
          : type === 'aDivider'
            ? textOf(props.text) || textOf(raw.title)
            : type === 'fcTitle'
              ? textOf(props.title) || title
              : flattenText(raw.children) ||
                textOf(raw.title) ||
                textOf(raw.value);
      result.push({
        accept: '',
        control: 'text',
        controlRules: [],
        disabled: false,
        display: {
          text,
          variant:
            type === 'aAlert'
              ? 'alert'
              : type === 'aDivider'
                ? 'divider'
                : type === 'fcTitle'
                  ? 'title'
                  : 'text',
        },
        hidden,
        info: textOf(raw.info) || textOf(props.description),
        key,
        kind: 'display',
        multiple: false,
        options: [],
        path,
        placeholder: '',
        required: false,
        title,
        type,
        validate: [],
      });
      return;
    }

    const resolution = resolveControl(type, raw, props);
    result.push({
      accept: textOf(props.accept),
      control: resolution.control,
      controlRules: normalizeControlRules(raw.control),
      disabled,
      hidden,
      info: textOf(raw.info),
      key,
      kind: 'field',
      max: numberOf(props.max),
      maxCount: numberOf(props.maxCount),
      min: numberOf(props.min),
      multiple: resolution.multiple,
      optionSource: resolution.optionSource,
      options: resolution.options,
      path,
      placeholder:
        textOf(props.placeholder) ||
        t('pages.app.start.validation.placeholderDefault', { title }),
      required,
      step: numberOf(props.step),
      title,
      type,
      validate,
      ...(field ? { field } : {}),
      ...(raw.value === undefined ? {} : { defaultValue: raw.value }),
      ...(resolution.unsupportedReason
        ? { unsupportedReason: resolution.unsupportedReason }
        : {}),
    });
  });
  return result;
}
