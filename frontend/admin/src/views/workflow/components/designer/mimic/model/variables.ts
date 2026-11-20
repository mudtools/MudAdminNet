/**
 * 条件字段字典。
 *
 * 当前没有在线表单字段元数据（S4 未启动），这里提供常用业务变量作为可选建议；
 * 用户始终可以切换到“自定义变量”输入任意后端变量名，不改变 skipCondition 契约。
 */
export type VariableValueType = 'number' | 'string';

export interface VariableOption {
  value: string;
  label: string;
  type: VariableValueType;
}

export const SUGGESTED_VARIABLES: VariableOption[] = [
  { value: 'amount', label: '金额', type: 'number' },
  { value: 'leaveDays', label: '请假天数', type: 'number' },
  { value: 'days', label: '天数', type: 'number' },
  { value: 'hours', label: '时长（小时）', type: 'number' },
  { value: 'leaveType', label: '请假类型', type: 'string' },
  { value: 'expenseType', label: '费用类型', type: 'string' },
  { value: 'applicantDeptId', label: '发起人部门', type: 'string' },
  { value: 'applicantUserId', label: '发起人', type: 'string' },
];

const NUMBER_PATTERN = /(amount|count|days|hours|money|num|price|score|total)/i;

/** 根据变量名推断值控件类型 */
export function variableType(name?: null | string): VariableValueType {
  if (!name) return 'string';
  const matched = SUGGESTED_VARIABLES.find((item) => item.value === name);
  if (matched) return matched.type;
  return NUMBER_PATTERN.test(name) ? 'number' : 'string';
}

/** 变量显示名；未知变量回退为变量名本身 */
export function variableLabel(name?: null | string): string {
  if (!name) return '';
  const matched = SUGGESTED_VARIABLES.find((item) => item.value === name);
  return matched ? `${matched.label}（${name}）` : name;
}

/** 合并建议变量与当前自定义变量，保证下拉能回显已配置值 */
export function mergeVariableOptions(
  current?: null | string,
): VariableOption[] {
  const options = [...SUGGESTED_VARIABLES];
  if (current && !options.some((item) => item.value === current)) {
    options.push({
      value: current,
      label: current,
      type: variableType(current),
    });
  }
  return options;
}
