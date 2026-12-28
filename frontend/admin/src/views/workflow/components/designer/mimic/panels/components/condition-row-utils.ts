import type {
  ConditionAst,
  ConditionCompareAst,
  ConditionComparisonValue,
  WorkflowConditionOperator,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import {
  CONDITION_OPERATOR_LABELS,
  formFieldReference,
  mergeVariableOptions,
  SYSTEM_VARIABLE_DESCRIPTORS,
} from '@mud/workflow/core';

/** 可视化条件的单行模型：字段 + 运算符 + 比较值。 */
export interface ConditionRow {
  key: string;
  field: string;
  operator: WorkflowConditionOperator;
  value: ConditionComparisonValue | null;
}

export type ConditionRowErrorCode =
  | 'dict-missing'
  | 'field-missing'
  | 'membership-empty'
  | 'not-in-options'
  | 'operator-unsupported'
  | 'range-incomplete'
  | 'remote-missing'
  | 'type-mismatch'
  | 'unsupported'
  | 'value-empty';

export interface ConditionRowError {
  code: ConditionRowErrorCode;
  /** 「不支持条件」的具体原因，来自描述符。 */
  reason?: string;
}

export function conditionDescriptorOf(
  field: string,
  descriptors: readonly WorkflowFieldDescriptor[],
): undefined | WorkflowFieldDescriptor {
  if (!field) return undefined;
  if (!field.startsWith('formData.')) {
    return SYSTEM_VARIABLE_DESCRIPTORS.find((item) => item.path === field);
  }
  const path = field.slice('formData.'.length);
  return descriptors.find((item) => item.path === path);
}

export function conditionFieldOptions(
  field: string,
  descriptors: readonly WorkflowFieldDescriptor[],
  currentLabel: (value: string) => string,
): { label: string; value: string }[] {
  const options = mergeVariableOptionLabels(field, descriptors);
  if (field && !options.some((item) => item.value === field)) {
    options.push({ label: currentLabel(field), value: field });
  }
  return options;
}

function mergeVariableOptionLabels(
  field: string,
  descriptors: readonly WorkflowFieldDescriptor[],
): { label: string; value: string }[] {
  // mergeVariableOptions 属于 core 的变量选项能力，这里只取其结果做展示包装。
  const merged = mergeVariableOptions(
    field.startsWith('formData.') ? undefined : field,
  ).map((item) => ({
    label: `${item.label}（${item.value}）`,
    value: item.value,
  }));
  for (const entry of descriptors) {
    if (!entry.conditionable) continue;
    const value = formFieldReference(entry.path);
    if (!merged.some((item) => item.value === value)) {
      merged.push({ label: `${entry.title} (${value})`, value });
    }
  }
  return merged;
}

export function conditionOperatorOptions(
  descriptor: undefined | WorkflowFieldDescriptor,
): { label: string; value: WorkflowConditionOperator }[] {
  return (descriptor?.allowedOperators ?? []).map((operator) => ({
    label: CONDITION_OPERATOR_LABELS[operator],
    value: operator,
  }));
}

/** 行级即时校验；空字段视为「未设置」，不算错误。 */
export function conditionRowError(
  row: ConditionRow,
  descriptor: undefined | WorkflowFieldDescriptor,
): ConditionRowError | null {
  if (!row.field) return null;
  if (!descriptor) return { code: 'field-missing' };
  if (!descriptor.conditionable) {
    return descriptor.unsupportedReason
      ? { code: 'unsupported', reason: descriptor.unsupportedReason }
      : { code: 'unsupported' };
  }
  if (!descriptor.allowedOperators.includes(row.operator)) {
    return { code: 'operator-unsupported' };
  }
  const value = row.value;
  if (value === null || value === undefined) return { code: 'value-empty' };
  const values = Array.isArray(value) ? value : [value];
  const isMembership = row.operator === 'in' || row.operator === 'notIn';
  const isRange = row.operator === 'between' || row.operator === 'notBetween';
  if (
    isMembership &&
    (values.length === 0 || values.some((item) => item === null))
  ) {
    return { code: 'membership-empty' };
  }
  if (
    isRange &&
    (values.length !== 2 || values.some((item) => item === null || item === ''))
  ) {
    return { code: 'range-incomplete' };
  }
  if (
    ['date', 'datetime', 'dept', 'string', 'user'].includes(
      descriptor.valueType,
    ) &&
    values.some((item) => typeof item !== 'string')
  ) {
    return { code: 'type-mismatch' };
  }
  if (
    descriptor.valueType === 'number' &&
    values.some((item) => typeof item !== 'number' || !Number.isFinite(item))
  ) {
    return { code: 'type-mismatch' };
  }
  if (
    descriptor.valueType === 'boolean' &&
    values.some((item) => typeof item !== 'boolean')
  ) {
    return { code: 'type-mismatch' };
  }
  const allowed = new Set(
    (descriptor.options ?? [])
      .filter((option) => !option.disabled)
      .map((option) => option.value),
  );
  if (
    descriptor.options?.length &&
    values.some((item) => item !== null && !allowed.has(item))
  ) {
    return { code: 'not-in-options' };
  }
  if (
    descriptor.optionSource?.kind === 'dict' &&
    !descriptor.optionSource.dictType
  ) {
    return { code: 'dict-missing' };
  }
  if (
    descriptor.optionSource?.kind === 'remote' &&
    !descriptor.optionSource.sourceKey
  ) {
    return { code: 'remote-missing' };
  }
  return null;
}

export function conditionCompareOf(
  row: ConditionRow,
): ConditionCompareAst | null {
  if (!row.field || row.value === null || row.value === undefined) return null;
  return {
    field: row.field,
    op: 'compare',
    operator: row.operator,
    value: row.value,
  };
}

/**
 * 仅当 AST 为单个比较，或「且/或」组且子项全为比较时可可视化编辑；
 * 出现嵌套组时返回 null，由高级表达式模式承接。
 */
export function flattenConditionAst(
  ast: ConditionAst,
): null | { compares: ConditionCompareAst[]; join: 'all' | 'any' } {
  if (ast.op === 'compare') {
    return { compares: [ast], join: 'all' };
  }
  const compares = ast.children.map((child) =>
    child.op === 'compare' ? child : null,
  );
  if (compares.some((child) => child === null)) return null;
  return {
    compares: compares as ConditionCompareAst[],
    join: ast.op === 'any' ? 'any' : 'all',
  };
}
