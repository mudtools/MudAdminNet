/** 工作流字段描述符：条件、字段权限与规则赋值共用的声明式元数据。 */

import { parseConditionPath } from './condition-path.js';

export const WorkflowFieldDescriptorVersion = 1 as const;

export const CONDITION_OPERATORS = [
  'eq',
  'ne',
  'gt',
  'ge',
  'lt',
  'le',
  'like',
  'notLike',
  'in',
  'notIn',
  'between',
  'notBetween',
] as const;

export type WorkflowConditionOperator = (typeof CONDITION_OPERATORS)[number];
export type WorkflowValueType =
  | 'array'
  | 'boolean'
  | 'date'
  | 'datetime'
  | 'dept'
  | 'number'
  | 'object'
  | 'string'
  | 'user';
export type WorkflowValueShape =
  'multiSelect' | 'object' | 'range' | 'scalar' | 'singleSelect';
export type WorkflowOptionValue = boolean | number | string;

export interface WorkflowFieldOption {
  disabled?: boolean;
  label: string;
  value: WorkflowOptionValue;
}

export type WorkflowFieldOptionSource =
  | { dictType: string; kind: 'dict' }
  | { kind: 'remote'; sourceKey: string }
  | { kind: 'static' };

export interface WorkflowFieldDescriptor {
  allowedOperators: WorkflowConditionOperator[];
  conditionable: boolean;
  controlType: string;
  field: string;
  multiple?: boolean;
  optionSource?: WorkflowFieldOptionSource;
  options?: WorkflowFieldOption[];
  path: string;
  permissionable: boolean;
  serverOwned: boolean;
  title: string;
  unsupportedReason?: string;
  valueShape: WorkflowValueShape;
  valueType: WorkflowValueType;
}

/** 不依赖 form-create 的纯规则输入，供在线 Schema 提取与业务描述符共用。 */
export interface WorkflowFieldRule {
  field: string;
  options?: unknown;
  path?: string;
  props?: Record<string, unknown>;
  title?: string;
  type: string;
}

export interface WorkflowControlSemantics {
  allowedOperators: WorkflowConditionOperator[];
  conditionable: boolean;
  controlType: string;
  multiple?: boolean;
  optionSource?: WorkflowFieldOptionSource;
  permissionable: boolean;
  serverOwned: boolean;
  unsupportedReason?: string;
  valueShape: WorkflowValueShape;
  valueType: WorkflowValueType;
}

const EQUALITY = ['eq', 'ne'] as const;
const ORDERING = ['eq', 'ne', 'gt', 'ge', 'lt', 'le'] as const;
const TEXT = [...ORDERING, 'like', 'notLike'] as const;
const MEMBERSHIP = ['in', 'notIn'] as const;
const RANGE = ['between', 'notBetween'] as const;
const FIELD_NAME = /^[A-Za-z_][A-Za-z0-9_]{0,63}$/;
const REMOTE_SOURCE_KEY = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;
const VALUE_TYPES = new Set<WorkflowValueType>([
  'array',
  'boolean',
  'date',
  'datetime',
  'dept',
  'number',
  'object',
  'string',
  'user',
]);
const VALUE_SHAPES = new Set<WorkflowValueShape>([
  'multiSelect',
  'object',
  'range',
  'scalar',
  'singleSelect',
]);
const FORBIDDEN_KEYS = new Set(['__proto__', 'constructor', 'prototype']);

/** 运算符中文名，供条件编辑器与摘要复用。 */
export const CONDITION_OPERATOR_LABELS: Record<
  WorkflowConditionOperator,
  string
> = {
  between: '介于',
  eq: '等于',
  ge: '大于等于',
  gt: '大于',
  in: '属于',
  le: '小于等于',
  lt: '小于',
  ne: '不等于',
  notBetween: '不介于',
  notIn: '不属于',
  notLike: '不包含',
  like: '包含',
};

function boolProp(props: Record<string, unknown>, key: string): boolean {
  return props[key] === true;
}

/** 从真实 rule.type 与规则配置派生值语义，绝不按字段名猜测。 */
export function getControlSemantics(
  controlType: string,
  props: Record<string, unknown> = {},
): WorkflowControlSemantics {
  const multiple = boolProp(props, 'multiple');
  const base = {
    controlType,
    conditionable: true,
    permissionable: true,
    serverOwned: false,
  };
  switch (controlType) {
    case 'aTreeSelect':
    case 'radio':
    case 'select':
      return {
        ...base,
        allowedOperators: multiple ? [...MEMBERSHIP] : [...EQUALITY],
        ...(multiple ? { multiple: true } : {}),
        valueShape: multiple ? 'multiSelect' : 'singleSelect',
        valueType: 'string',
      };
    case 'billCode':
      return {
        ...base,
        allowedOperators: [],
        conditionable: false,
        permissionable: false,
        serverOwned: true,
        unsupportedReason: '服务端托管字段不参与设计态条件与字段权限',
        valueShape: 'scalar',
        valueType: 'string',
      };
    case 'cascader':
      return unsupported('级联值包含路径数组，不支持字段条件');
    case 'checkbox':
      return {
        ...base,
        allowedOperators: [...MEMBERSHIP],
        multiple: true,
        valueShape: 'multiSelect',
        valueType: 'string',
      };
    case 'datePicker':
    case 'timePicker': {
      const type =
        typeof props.type === 'string' ? props.type.toLowerCase() : '';
      const range = type.endsWith('range') || props.range === true || multiple;
      const format =
        typeof props.valueFormat === 'string' ? props.valueFormat : '';
      const valueType =
        type.includes('datetime') || /[hHsS]/.test(format)
          ? 'datetime'
          : 'date';
      return range
        ? {
            ...base,
            allowedOperators: [...RANGE],
            multiple: true,
            valueShape: 'range',
            valueType,
          }
        : {
            ...base,
            allowedOperators: [...ORDERING],
            valueShape: 'scalar',
            valueType,
          };
    }
    case 'deptSelect':
      return {
        ...base,
        allowedOperators: multiple ? [...MEMBERSHIP] : [...EQUALITY],
        ...(multiple ? { multiple: true } : {}),
        valueShape: multiple ? 'multiSelect' : 'singleSelect',
        valueType: 'dept',
      };
    case 'dictSelect': {
      const dictType =
        typeof props.dictType === 'string' ? props.dictType.trim() : '';
      return {
        ...base,
        allowedOperators: multiple ? [...MEMBERSHIP] : [...EQUALITY],
        ...(dictType
          ? { optionSource: { kind: 'dict' as const, dictType } }
          : {}),
        ...(multiple ? { multiple: true } : {}),
        valueShape: multiple ? 'multiSelect' : 'singleSelect',
        valueType: 'string',
      };
    }
    case 'fcEditor':
    case 'signaturePad':
    case 'upload':
      return unsupported('附件、富文本与签名不支持字段条件');
    case 'group':
    case 'subForm':
      return unsupported('子表单容器不支持字段条件', false);
    case 'input':
    case 'textarea':
      return {
        ...base,
        allowedOperators: [...TEXT],
        valueShape: 'scalar',
        valueType: 'string',
      };
    case 'inputNumber':
    case 'rate':
      return {
        ...base,
        allowedOperators: [...ORDERING],
        valueShape: 'scalar',
        valueType: 'number',
      };
    case 'remoteSelect': {
      const sourceKey =
        typeof props.sourceKey === 'string' ? props.sourceKey.trim() : '';
      return {
        ...base,
        allowedOperators: multiple ? [...MEMBERSHIP] : [...EQUALITY],
        ...(sourceKey && REMOTE_SOURCE_KEY.test(sourceKey)
          ? { optionSource: { kind: 'remote' as const, sourceKey } }
          : {}),
        ...(multiple ? { multiple: true } : {}),
        valueShape: multiple ? 'multiSelect' : 'singleSelect',
        // 远程选择沿用现有组织标识语义，不按未登记的 handlerType 扩展类型。
        valueType: 'dept',
      };
    }
    case 'slider':
      return props.range === true
        ? {
            ...base,
            allowedOperators: [...RANGE],
            valueShape: 'range',
            valueType: 'number',
          }
        : multiple
          ? {
              ...base,
              allowedOperators: [...MEMBERSHIP],
              multiple: true,
              valueShape: 'multiSelect',
              valueType: 'number',
            }
          : {
              ...base,
              allowedOperators: [...ORDERING],
              valueShape: 'scalar',
              valueType: 'number',
            };
    case 'switch':
      return {
        ...base,
        allowedOperators: [...EQUALITY],
        valueShape: 'scalar',
        valueType: 'boolean',
      };
    case 'userSelect':
      return {
        ...base,
        allowedOperators: multiple ? [...MEMBERSHIP] : [...EQUALITY],
        ...(multiple ? { multiple: true } : {}),
        valueShape: multiple ? 'multiSelect' : 'singleSelect',
        valueType: 'user',
      };
    default:
      return unsupported('布局或未登记控件不支持字段条件');
  }
}

function unsupported(
  reason: string,
  permissionable = true,
): WorkflowControlSemantics {
  return {
    allowedOperators: [],
    conditionable: false,
    controlType: '',
    permissionable,
    serverOwned: false,
    unsupportedReason: reason,
    valueShape: 'object',
    valueType: 'object',
  };
}

/** 将静态选项收敛为 JSON 标量；动态选项不得复制进描述符。 */
export function normalizeStaticOptions(raw: unknown): WorkflowFieldOption[] {
  if (!Array.isArray(raw)) return [];
  const result: WorkflowFieldOption[] = [];
  for (const item of raw) {
    if (!item || typeof item !== 'object' || Array.isArray(item)) continue;
    const value = (item as Record<string, unknown>).value;
    if (!isOptionValue(value)) continue;
    const label = (item as Record<string, unknown>).label;
    result.push({
      label: typeof label === 'string' ? label : String(value),
      value,
      ...((item as Record<string, unknown>).disabled === true
        ? { disabled: true }
        : {}),
    });
  }
  return result;
}

export function isOptionValue(value: unknown): value is WorkflowOptionValue {
  return (
    typeof value === 'string' ||
    typeof value === 'boolean' ||
    (typeof value === 'number' && Number.isFinite(value))
  );
}

/** 由纯规则输入构建完整描述符；子表单行字段不开放跨行条件。 */
export function deriveFieldDescriptor(
  rule: WorkflowFieldRule,
  options: { insideSubForm?: boolean } = {},
): WorkflowFieldDescriptor {
  const semantics = getControlSemantics(rule.type, rule.props ?? {});
  if (!semantics.controlType) {
    Object.assign(semantics, { controlType: rule.type });
  }
  const isStaticChoice = [
    'aTreeSelect',
    'checkbox',
    'radio',
    'select',
  ].includes(rule.type);
  const staticOptions = isStaticChoice
    ? normalizeStaticOptions(rule.options)
    : [];
  const optionValueType = staticOptions[0]
    ? typeof staticOptions[0].value
    : undefined;
  const conditionable = semantics.conditionable && !options.insideSubForm;
  return {
    field: rule.field,
    path: rule.path ?? rule.field,
    title: rule.title ?? rule.field,
    ...semantics,
    ...(optionValueType === 'number' || optionValueType === 'boolean'
      ? { valueType: optionValueType }
      : {}),
    allowedOperators: conditionable ? [...semantics.allowedOperators] : [],
    conditionable,
    ...(semantics.multiple === undefined
      ? {}
      : { multiple: semantics.multiple }),
    ...(staticOptions.length > 0
      ? { options: staticOptions, optionSource: { kind: 'static' as const } }
      : {}),
    ...(!conditionable
      ? {
          unsupportedReason:
            options.insideSubForm && semantics.unsupportedReason
              ? semantics.unsupportedReason
              : options.insideSubForm
                ? '子表单行字段不支持跨行条件'
                : semantics.unsupportedReason,
        }
      : {}),
  };
}

/** 描述符结构校验；返回 null 表示通过。 */
export function validateFieldDescriptor(value: unknown): null | string {
  if (!value || typeof value !== 'object' || Array.isArray(value))
    return '字段描述符必须是对象';
  const item = value as Partial<WorkflowFieldDescriptor>;
  if (
    typeof item.field !== 'string' ||
    !FIELD_NAME.test(item.field) ||
    FORBIDDEN_KEYS.has(item.field)
  ) {
    return '字段名非法';
  }
  if (typeof item.path !== 'string') return '字段路径非法';
  const path = parseConditionPath(formFieldReference(item.path));
  const lastSegment = path?.segments.at(-1);
  if (
    !path ||
    !lastSegment ||
    lastSegment.kind !== 'key' ||
    lastSegment.key !== item.field
  ) {
    return '字段路径非法或末段与字段名不一致';
  }
  if (typeof item.title !== 'string' || !item.title.trim())
    return '字段标题不能为空';
  if (typeof item.controlType !== 'string' || !item.controlType)
    return '字段控件类型不能为空';
  if (!VALUE_TYPES.has(item.valueType as WorkflowValueType))
    return '字段值类型非法';
  if (!VALUE_SHAPES.has(item.valueShape as WorkflowValueShape))
    return '字段值形状非法';
  if (item.multiple !== undefined && typeof item.multiple !== 'boolean')
    return '字段多选标记必须是布尔值';
  if (!Array.isArray(item.allowedOperators)) return '字段运算符必须是数组';
  if (
    item.allowedOperators.some(
      (operator) =>
        !(CONDITION_OPERATORS as readonly string[]).includes(operator),
    )
  ) {
    return '字段包含不支持的运算符';
  }
  if (
    typeof item.conditionable !== 'boolean' ||
    typeof item.permissionable !== 'boolean' ||
    typeof item.serverOwned !== 'boolean'
  ) {
    return '字段能力标记必须是布尔值';
  }
  if (item.serverOwned && (item.conditionable || item.permissionable))
    return '服务端托管字段不能配置条件或权限';
  if (item.conditionable && item.allowedOperators.length === 0)
    return '可条件字段至少需要一个运算符';
  if (!item.conditionable && item.allowedOperators.length > 0)
    return '不可条件字段不能声明运算符';
  if (item.options !== undefined && !Array.isArray(item.options))
    return '静态选项必须是数组';
  if (
    item.options?.some(
      (option) =>
        !option ||
        typeof option.label !== 'string' ||
        !isOptionValue(option.value) ||
        (option.disabled !== undefined && typeof option.disabled !== 'boolean'),
    )
  ) {
    return '静态选项格式非法';
  }
  if (
    item.options &&
    item.options.length > 0 &&
    item.optionSource?.kind === 'static'
  ) {
    const valueTypes = new Set(
      item.options.map((option) => typeof option.value),
    );
    if (valueTypes.size > 1) return '静态选项值类型必须一致';
    const valueType = [...valueTypes][0];
    if (valueType !== item.valueType) return '静态选项值与字段值类型不一致';
  }
  const source = item.optionSource;
  if (source === undefined) {
    return item.options === undefined ? null : '静态选项缺少选项来源';
  }
  if (!source || typeof source !== 'object' || Array.isArray(source)) {
    return '选项来源格式非法';
  }
  if (source?.kind === 'static') {
    if (item.options === undefined) return '静态选项来源缺少 options';
  } else if (source?.kind === 'dict') {
    if (typeof source.dictType !== 'string' || !source.dictType.trim())
      return '字典选项缺少字典类型';
    if (item.options !== undefined) return '字典选项不得复制静态选项';
  } else if (source?.kind === 'remote') {
    if (
      typeof source.sourceKey !== 'string' ||
      !REMOTE_SOURCE_KEY.test(source.sourceKey)
    )
      return '远程选项来源非法';
    if (item.options !== undefined) return '远程选项不得复制静态选项';
  } else {
    return '选项来源格式非法';
  }
  return null;
}

/** 表单字段在条件 AST 中的统一引用。 */
export function formFieldReference(path: string): string {
  return `formData.${path}`;
}
