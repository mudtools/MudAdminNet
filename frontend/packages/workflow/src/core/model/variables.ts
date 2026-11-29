/** 显式系统变量目录；类型由声明式描述符提供，不按变量名猜测。 */

import type {
  WorkflowConditionOperator,
  WorkflowFieldDescriptor,
} from '../form-field-descriptor.js';

export interface VariableOption {
  label: string;
  value: string;
}

const ORDERING: WorkflowConditionOperator[] = [
  'eq',
  'ne',
  'gt',
  'ge',
  'lt',
  'le',
];
const TEXT: WorkflowConditionOperator[] = [...ORDERING, 'like', 'notLike'];

export const SYSTEM_VARIABLE_DESCRIPTORS: readonly WorkflowFieldDescriptor[] = [
  {
    allowedOperators: TEXT,
    conditionable: true,
    controlType: 'system',
    field: 'businessId',
    path: 'businessId',
    permissionable: false,
    serverOwned: false,
    title: '业务标识',
    valueShape: 'scalar',
    valueType: 'string',
  },
  {
    allowedOperators: ORDERING,
    conditionable: true,
    controlType: 'system',
    field: 'initiator',
    path: 'initiator',
    permissionable: false,
    serverOwned: false,
    title: '发起人',
    valueShape: 'scalar',
    valueType: 'number',
  },
  {
    allowedOperators: ORDERING,
    conditionable: true,
    controlType: 'system',
    field: 'initiatorDeptId',
    path: 'initiatorDeptId',
    permissionable: false,
    serverOwned: false,
    title: '发起人部门',
    valueShape: 'scalar',
    valueType: 'number',
  },
];

export const SYSTEM_VARIABLES: VariableOption[] =
  SYSTEM_VARIABLE_DESCRIPTORS.map((item) => ({
    label: item.title,
    value: item.path,
  }));

export function variableLabel(name?: null | string): string {
  if (!name) return '';
  const matched = SYSTEM_VARIABLES.find((item) => item.value === name);
  return matched ? `${matched.label}（${name}）` : name;
}

/** 合并显式系统变量与当前值，保证高级表达式中的已配置变量能够回显。 */
export function mergeVariableOptions(
  current?: null | string,
): VariableOption[] {
  const options = [...SYSTEM_VARIABLES];
  if (current && !options.some((item) => item.value === current)) {
    options.push({ label: current, value: current });
  }
  return options;
}
