export interface ControlFieldItem {
  field: string;
  key: string;
  node: any;
  path: string;
  scopeId: string;
  title: string;
}

export type ControlValueType = 'boolean' | 'json' | 'number' | 'string';

type Translate = (key: string, args?: Record<string, unknown>) => string;

const CONTROL_EXCLUDED_TYPES = new Set([
  'aAlert',
  'aDivider',
  'col',
  'div',
  'fcRow',
  'fcTitle',
  'group',
  'subForm',
]);
const controlMethodLabels: Record<string, string> = {
  disabled: 'pages.workflow.form.control.methodDisabled',
  display: 'pages.workflow.form.control.methodDisplay',
  required: 'pages.workflow.form.control.methodRequired',
};

/** 布局 children 属于同层；每个子表 props.rule 使用独立字段作用域 */
export function collectControlFields(
  nodes: any[],
  t: Translate,
  scopeId = '',
  scopeLabel = t('pages.workflow.form.control.rootScope'),
  pathPrefix = '',
  target: ControlFieldItem[] = [],
) {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object' || Array.isArray(node)) continue;
    if (node.type === 'subForm' || node.type === 'group') {
      const field = typeof node.field === 'string' ? node.field : 'subForm';
      const subPath = `${pathPrefix}${field}[]`;
      collectControlFields(
        Array.isArray(node.props?.rule) ? node.props.rule : [],
        t,
        `${scopeId}${field}.`,
        t('pages.workflow.form.control.subFormScope', {
          name: node.title || field,
        }),
        `${subPath}.`,
        target,
      );
      continue;
    }
    if (Array.isArray(node.children)) {
      collectControlFields(
        node.children,
        t,
        scopeId,
        scopeLabel,
        pathPrefix,
        target,
      );
    }
    if (
      typeof node.field === 'string' &&
      !CONTROL_EXCLUDED_TYPES.has(node.type)
    ) {
      const path = `${pathPrefix}${node.field}`;
      target.push({
        field: node.field,
        key: `${scopeId}${node.field}`,
        node,
        path: `${scopeLabel} / ${path}`,
        scopeId,
        title: typeof node.title === 'string' ? node.title : node.field,
      });
    }
  }
  return target;
}

export function inferControlValueType(value: unknown): ControlValueType {
  if (Array.isArray(value) || (value && typeof value === 'object')) {
    return 'json';
  }
  if (typeof value === 'number') return 'number';
  if (typeof value === 'boolean') return 'boolean';
  return 'string';
}

export function parseControlValue(
  text: string,
  valueType: ControlValueType,
  condition: string,
  needsValue: boolean,
): { ok: boolean; value?: unknown } {
  if (!needsValue) return { ok: true };
  if (valueType === 'string') return { ok: true, value: text };
  if (valueType === 'number') {
    const value = Number(text);
    return text.trim() && Number.isFinite(value)
      ? { ok: true, value }
      : { ok: false };
  }
  if (valueType === 'boolean') {
    return text === 'true' || text === 'false'
      ? { ok: true, value: text === 'true' }
      : { ok: false };
  }
  try {
    const value = JSON.parse(text);
    if (['in', 'notIn'].includes(condition) && !Array.isArray(value)) {
      return { ok: false };
    }
    return { ok: true, value };
  } catch {
    return { ok: false };
  }
}

export function controlEntryText(entry: any, t: Translate) {
  if (!entry || typeof entry !== 'object') {
    return t('pages.workflow.form.control.invalidEntry');
  }
  const targets = Array.isArray(entry.rule)
    ? entry.rule.join(t('pages.workflow.form.control.separator'))
    : t('pages.workflow.form.control.noTarget');
  const condition = entry.condition ?? '==';
  const value =
    condition === 'empty' || condition === 'notEmpty'
      ? condition
      : `${condition} ${JSON.stringify(entry.value)}`;
  const method = entry.method ?? 'disabled';
  return `${targets} · ${t(controlMethodLabels[method] ?? method)} · ${value}`;
}
