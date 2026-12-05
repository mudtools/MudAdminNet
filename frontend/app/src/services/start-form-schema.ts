/**
 * 移动端通用表单渲染器的纯逻辑层（不依赖任何 UI 运行时）。
 *
 * 与后端 `MudAdmin.Modules.Workflow/Application/WorkflowFormRuleValidator` 保持同一契约：
 * - 包装：`{ schemaVersion: 1, engine: 'form-create', engineVersion, rule, option }`；
 * - 只渲染白名单控件类型，布局容器拍平、子表单/分组保留层级；
 * - 字段权限（hidden/readonly/required）按 `parent.child` 路径应用，提交前剥离 hidden；
 * - 客户端校验只是第一道，服务端发起时仍会按同一口径再校验一次。
 *
 * 公式求值与控件清单复用 `@mud/workflow/core`，本文件不重复实现表达式引擎。
 */

import { applyFormulaValues } from '@mud/workflow/core';

export const START_FORM_SCHEMA_VERSION = 1;
export const START_FORM_ENGINE = 'form-create';

export type StartFormFieldPermission =
  'editable' | 'hidden' | 'readonly' | 'required';

export type StartFormOptionValue = boolean | number | string;

export interface StartFormOption {
  disabled?: boolean;
  label: string;
  value: StartFormOptionValue;
}

export type StartFormOptionSource =
  | { dictType: string; kind: 'dict' }
  | { handlerType: '用户' | '部门'; kind: 'handler' }
  | { kind: 'remote'; sourceKey: string }
  | { kind: 'static' };

export type StartFormControl =
  | 'billCode'
  | 'date'
  | 'dateRange'
  | 'multi'
  | 'number'
  | 'password'
  | 'rate'
  | 'single'
  | 'slider'
  | 'switch'
  | 'text'
  | 'textarea'
  | 'time'
  | 'timeRange'
  | 'unsupported'
  | 'upload';

export type StartFormNodeKind = 'container' | 'display' | 'field' | 'rows';

export interface StartFormValidateRule {
  max?: number;
  message?: string;
  min?: number;
  pattern?: string;
  required: boolean;
}

/** 声明式联动条目（rule.control），语义与后端兜底一致。 */
export interface StartFormControlRule {
  condition: string;
  method: 'disabled' | 'display' | 'required';
  targets: string[];
  value?: unknown;
}

export interface StartFormDisplay {
  text: string;
  variant: 'alert' | 'divider' | 'text' | 'title';
}

export interface StartFormNode {
  accept: string;
  children?: StartFormNode[];
  control: StartFormControl;
  controlRules: StartFormControlRule[];
  defaultValue?: unknown;
  disabled: boolean;
  display?: StartFormDisplay;
  field?: string;
  hidden: boolean;
  info: string;
  key: string;
  kind: StartFormNodeKind;
  max?: number;
  maxCount?: number;
  min?: number;
  multiple: boolean;
  optionSource?: StartFormOptionSource;
  options: StartFormOption[];
  path: string;
  placeholder: string;
  required: boolean;
  step?: number;
  title: string;
  type: string;
  unsupportedReason?: string;
  validate: StartFormValidateRule[];
}

export interface StartFormSchema {
  engine: string;
  engineVersion: string;
  option: Record<string, unknown>;
  rule: unknown[];
  schemaVersion: number;
}

export interface StartFormLinkageState {
  disabled?: boolean;
  hidden?: boolean;
  required?: boolean;
}

type RuleNode = Record<string, any>;

/** 分组（对象）容器：子规则在 props.rule。 */
const CONTAINER_TYPES = new Set(['subForm']);
/** 子表单（数组）容器：子规则在 props.rule。 */
const ROWS_TYPES = new Set(['group']);
const DISPLAY_TYPES = new Set(['aAlert', 'aDivider', 'fcTitle']);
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

const UNSUPPORTED_REASONS: Record<string, string> = {
  aTransfer: '穿梭框',
  cascader: '级联选择',
  fcEditor: '富文本',
  signaturePad: '手写签名',
  tableForm: '表格表单',
  tree: '树形控件',
};

const CONTROL_CONDITIONS = new Set([
  '!=',
  '<',
  '<=',
  '==',
  '>',
  '>=',
  'empty',
  'in',
  'notEmpty',
  'notIn',
]);
const CONTROL_METHODS = new Set(['disabled', 'display', 'required']);
const FIELD_PATTERN = /^[A-Za-z_]\w{0,63}$/;
const REMOTE_SOURCE_KEY = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;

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

/** 解析后端存储的包装 JSON；非法时抛出带中文文案的错误。 */
export function parseStartFormRule(content?: null | string): StartFormSchema {
  if (!content || !content.trim()) {
    throw new Error('该流程尚未配置可填写的表单内容。');
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(content);
  } catch {
    throw new Error('表单内容不是合法 JSON。');
  }
  if (!isRecord(parsed)) {
    throw new Error('表单内容必须是 JSON 对象。');
  }
  if (parsed.schemaVersion !== START_FORM_SCHEMA_VERSION) {
    throw new Error(
      `表单内容 schemaVersion 必须为 ${START_FORM_SCHEMA_VERSION}。`,
    );
  }
  if (parsed.engine !== START_FORM_ENGINE) {
    throw new Error(`表单内容 engine 必须为 ${START_FORM_ENGINE}。`);
  }
  if (!Array.isArray(parsed.rule)) {
    throw new Error('表单内容缺少 rule 数组。');
  }
  if (
    parsed.engineVersion !== undefined &&
    typeof parsed.engineVersion !== 'string'
  ) {
    throw new Error('表单内容 engineVersion 必须是字符串。');
  }
  if (parsed.option !== undefined && !isRecord(parsed.option)) {
    throw new Error('表单内容 option 必须是对象。');
  }
  return {
    engine: parsed.engine,
    engineVersion: parsed.engineVersion ?? '',
    option: isRecord(parsed.option) ? parsed.option : {},
    rule: parsed.rule,
    schemaVersion: parsed.schemaVersion,
  };
}

/** 字段权限既可能是对象，也可能是后端透传的 JSON 字符串。 */
export function parseFieldPermissions(
  raw?: null | Record<string, string> | string,
): Record<string, StartFormFieldPermission | string> | undefined {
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
  const result: Record<string, StartFormFieldPermission | string> = {};
  for (const [key, value] of Object.entries(source)) {
    if (typeof value === 'string' && value.trim()) {
      result[key.trim()] = value.trim();
    }
  }
  return Object.keys(result).length > 0 ? result : undefined;
}

function normalizeOptions(raw: unknown): StartFormOption[] {
  if (!Array.isArray(raw)) return [];
  const result: StartFormOption[] = [];
  for (const item of raw) {
    if (!isRecord(item)) continue;
    const value = item.value;
    if (
      typeof value !== 'string' &&
      typeof value !== 'boolean' &&
      !(typeof value === 'number' && Number.isFinite(value))
    ) {
      continue;
    }
    const label = item.label;
    result.push({
      label: typeof label === 'string' && label.trim() ? label : String(value),
      value,
      ...(item.disabled === true ? { disabled: true } : {}),
    });
  }
  return result;
}

/** 静态选项是否为单层结构（含 children 的树形选项移动端不渲染）。 */
function isFlatOptions(raw: unknown): boolean {
  if (!Array.isArray(raw)) return false;
  return raw.every((item) => !isRecord(item) || item.children === undefined);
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
    if (!CONTROL_CONDITIONS.has(condition)) continue;
    const method = textOf(entry.method);
    if (method && !CONTROL_METHODS.has(method)) continue;
    result.push({
      condition,
      method: (method || 'display') as StartFormControlRule['method'],
      targets,
      ...(entry.value === undefined ? {} : { value: entry.value }),
    });
  }
  return result;
}

interface ControlResolution {
  control: StartFormControl;
  multiple: boolean;
  optionSource?: StartFormOptionSource;
  options: StartFormOption[];
  unsupportedReason?: string;
}

function resolveControl(
  type: string,
  node: RuleNode,
  props: RuleNode,
): ControlResolution {
  const multiple = boolOf(props.multiple);
  const staticOptions = normalizeOptions(node.options);
  const unsupported = (reason: string): ControlResolution => ({
    control: 'unsupported',
    multiple,
    options: [],
    unsupportedReason: reason,
  });

  switch (type) {
    case 'aTreeSelect': {
      if (!isFlatOptions(node.options)) {
        return unsupported('树形选择的层级数据暂不支持在移动端填写');
      }
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { kind: 'static' },
        options: staticOptions,
      };
    }
    case 'billCode':
      return { control: 'billCode', multiple: false, options: [] };
    case 'checkbox':
      return {
        control: 'multi',
        multiple: true,
        optionSource: { kind: 'static' },
        options: staticOptions,
      };
    case 'datePicker':
    case 'timePicker': {
      const kind = textOf(props.type).toLowerCase();
      const range = kind.endsWith('range') || boolOf(props.range) || multiple;
      const isDate = type === 'datePicker';
      return {
        control: isDate
          ? range
            ? 'dateRange'
            : 'date'
          : range
            ? 'timeRange'
            : 'time',
        multiple: range,
        options: [],
      };
    }
    case 'deptSelect':
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { handlerType: '部门', kind: 'handler' },
        options: [],
      };
    case 'dictSelect': {
      const dictType = textOf(props.dictType);
      if (!dictType) {
        return unsupported('字典选择缺少字典类型配置');
      }
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { dictType, kind: 'dict' },
        options: [],
      };
    }
    case 'div':
      return { control: 'text', multiple: false, options: [] };
    case 'group':
    case 'subForm':
      return { control: 'text', multiple: false, options: [] };
    case 'input': {
      const inputType = textOf(props.type);
      return {
        control:
          inputType === 'textarea'
            ? 'textarea'
            : inputType === 'password'
              ? 'password'
              : 'text',
        multiple: false,
        options: [],
      };
    }
    case 'inputNumber':
      return { control: 'number', multiple: false, options: [] };
    case 'radio':
      return {
        control: 'single',
        multiple: false,
        optionSource: { kind: 'static' },
        options: staticOptions,
      };
    case 'rate':
      return { control: 'rate', multiple: false, options: [] };
    case 'remoteSelect': {
      const sourceKey = textOf(props.sourceKey);
      if (!REMOTE_SOURCE_KEY.test(sourceKey)) {
        return unsupported('远程选择缺少有效的数据源登记键');
      }
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { kind: 'remote', sourceKey },
        options: [],
      };
    }
    case 'select':
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { kind: 'static' },
        options: staticOptions,
      };
    case 'slider':
      return boolOf(props.range)
        ? unsupported('区间滑块暂不支持在移动端填写')
        : { control: 'slider', multiple: false, options: [] };
    case 'switch':
      return { control: 'switch', multiple: false, options: [] };
    case 'upload':
      return { control: 'upload', multiple: true, options: [] };
    case 'userSelect':
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { handlerType: '用户', kind: 'handler' },
        options: [],
      };
    default:
      return unsupported(
        UNSUPPORTED_REASONS[type] ?? `${type} 控件暂不支持在移动端填写`,
      );
  }
}

interface BuildContext {
  keyPrefix: string;
  parentPath: string;
  permissions?: Record<string, StartFormFieldPermission | string>;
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
  permissions?: Record<string, StartFormFieldPermission | string>,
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

    if (ROWS_TYPES.has(type) || CONTAINER_TYPES.has(type)) {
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
      placeholder: textOf(props.placeholder) || `请填写${title}`,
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

/** 读取点分路径（数字段按数组下标处理）。 */
export function readPath(data: unknown, path: string): unknown {
  if (!path) return data;
  let current: unknown = data;
  for (const segment of path.split('.')) {
    if (current === null || current === undefined) return undefined;
    if (Array.isArray(current)) {
      current = current[Number(segment)];
    } else if (typeof current === 'object') {
      current = (current as Record<string, unknown>)[segment];
    } else {
      return undefined;
    }
  }
  return current;
}

function emptyValue(control: StartFormControl, multiple: boolean): unknown {
  if (multiple) return [];
  switch (control) {
    case 'multi':
      return [];
    case 'number':
    case 'rate':
    case 'slider':
      return null;
    case 'switch':
      return false;
    default:
      return '';
  }
}

/** 按节点树生成初始数据（默认值优先，缺失时给控件的零值）。 */
export function createStartFormData(
  nodes: StartFormNode[],
): Record<string, unknown> {
  const data: Record<string, unknown> = {};
  for (const node of nodes) {
    if (node.kind === 'display' || !node.field) continue;
    if (node.kind === 'container') {
      data[node.field] = createStartFormData(node.children ?? []);
      continue;
    }
    if (node.kind === 'rows') {
      data[node.field] = [];
      continue;
    }
    data[node.field] =
      node.defaultValue === undefined
        ? emptyValue(node.control, node.multiple)
        : node.defaultValue;
  }
  return data;
}

/** 子表单新增一行时的初始数据。 */
export function createStartFormRow(node: StartFormNode): unknown {
  return createStartFormData(node.children ?? []);
}

function isEmptyValue(value: unknown): boolean {
  if (value === null || value === undefined) return true;
  if (typeof value === 'string') return value.trim().length === 0;
  if (Array.isArray(value)) return value.length === 0;
  return false;
}

function measureValue(value: unknown): number | undefined {
  if (typeof value === 'number')
    return Number.isFinite(value) ? value : undefined;
  if (typeof value === 'string')
    return value.length > 0 ? value.length : undefined;
  if (Array.isArray(value)) return value.length > 0 ? value.length : undefined;
  return undefined;
}

function matchCondition(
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
 * 声明式联动求值：同层字段互不影响，只在当前作用域内生效。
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

function validateLeaf(
  node: StartFormNode,
  value: unknown,
  linkage: StartFormLinkageState | undefined,
): string {
  const required = node.required || linkage?.required === true;
  if (required && isEmptyValue(value)) {
    return (
      node.validate.find((item) => item.required && item.message)?.message ??
      `请填写${node.title}`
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
      if (!matched) return rule.message ?? '格式不正确';
    }
    const measure = measureValue(value);
    if (measure === undefined) continue;
    if (rule.min !== undefined && measure < rule.min) {
      return rule.message ?? `不能小于 ${rule.min}`;
    }
    if (rule.max !== undefined && measure > rule.max) {
      return rule.message ?? `不能大于 ${rule.max}`;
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
    if (node.hidden || linkage[node.field]?.hidden) continue;
    if (node.control === 'unsupported') continue;
    const message = validateLeaf(
      node,
      readPath(scopeData, node.field),
      linkage[node.field],
    );
    if (message) errors[path] = message;
  }
}

/** 收集当前可见且移动端无法渲染的字段标题，用于显式提示而不是静默丢字段。 */
export function collectUnsupportedFields(nodes: StartFormNode[]): string[] {
  const result: string[] = [];
  for (const node of nodes) {
    if (node.kind === 'display') continue;
    if (node.kind === 'container' || node.kind === 'rows') {
      result.push(...collectUnsupportedFields(node.children ?? []));
      continue;
    }
    if (node.hidden) continue;
    if (node.control === 'unsupported') {
      result.push(`${node.title}（${node.unsupportedReason ?? '暂不支持'}）`);
    }
  }
  return result;
}

function cloneJson(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(cloneJson);
  if (isRecord(value)) {
    const result: Record<string, unknown> = {};
    for (const [key, child] of Object.entries(value)) {
      result[key] = cloneJson(child);
    }
    return result;
  }
  return value;
}

function removeByPath(
  container: unknown,
  segments: string[],
  index: number,
): void {
  if (index >= segments.length) return;
  if (Array.isArray(container)) {
    container.forEach((item) => removeByPath(item, segments, index));
    return;
  }
  if (!isRecord(container)) return;
  const key = segments[index];
  if (key === undefined) return;
  if (index === segments.length - 1) {
    Reflect.deleteProperty(container, key);
    return;
  }
  removeByPath(container[key], segments, index + 1);
}

/** 提交前剥离 hidden 字段（第一道，后端仍会再剥离一次）。 */
export function stripHiddenFields(
  data: Record<string, unknown>,
  permissions?: Record<string, StartFormFieldPermission | string>,
): Record<string, unknown> {
  if (!permissions) return data;
  const result = cloneJson(data) as Record<string, unknown>;
  for (const [path, mode] of Object.entries(permissions)) {
    if (mode === 'hidden') removeByPath(result, path.split('.'), 0);
  }
  return result;
}

/** 公式重算：前端只影响交互体验，服务端发起时会按同一表达式再算一次。 */
export function applyStartFormFormulas(
  rule: unknown[],
  data: Record<string, unknown>,
): { changed: boolean; values: Record<string, unknown> } {
  return applyFormulaValues(rule as any[], data as Record<string, any>);
}
