import type { ConditionCompareAst } from '../../condition-ast.js';
import type { WorkflowFieldDescriptor } from '../../form-field-descriptor.js';
import type { Branch, BranchStep } from '../types.js';
import type { ValidationContext } from './context.js';

import { decodeConditionAst, walkConditionAst } from '../../condition-ast.js';
import { parseConditionPath } from '../../condition-path.js';
import {
  validateAssignmentExpression,
  validateConditionDsl,
} from '../condition.js';
import { SYSTEM_VARIABLE_DESCRIPTORS, SYSTEM_VARIABLES } from '../variables.js';

const BUILTIN_DECISION_FIELDS = new Set(
  SYSTEM_VARIABLES.map((item) => item.value),
);

/** 规则集：else 唯一且居末，赋值目标存在且表达式通过安全解析器校验。 */
export function validateDecision(
  step: BranchStep,
  context: ValidationContext,
): void {
  const { descriptorsByPath, hasFieldCatalog } = context;
  const fieldSet = hasFieldCatalog
    ? new Set([...BUILTIN_DECISION_FIELDS, ...descriptorsByPath.keys()])
    : null;
  const label = step.name?.trim() || '规则集';
  const elseIndexes = step.branches
    .map((branch, index) => ((branch.condition ?? '').trim() ? -1 : index))
    .filter((index) => index >= 0);
  if (elseIndexes.length !== 1) {
    context.addError(
      `规则集「${label}」必须且只能配置一条 else 规则（条件留空）`,
      { stepId: step.id, field: 'branch' },
    );
  } else if (elseIndexes[0] !== step.branches.length - 1) {
    context.addError(`规则集「${label}」else 规则必须位于最后`, {
      stepId: step.id,
      field: 'branch',
    });
  }

  step.branches.forEach((branch, index) => {
    (branch.assignments ?? []).forEach((item, assignmentIndex) => {
      const position = `第 ${index + 1} 条规则第 ${assignmentIndex + 1} 个赋值`;
      if (!item.variable.trim()) {
        context.addError(`规则集「${label}」${position}缺少变量名`, {
          stepId: step.id,
          branchId: branch.id,
          field: 'assignments',
        });
      }
      if (
        fieldSet &&
        item.variable.trim() &&
        !fieldSet.has(item.variable.trim())
      ) {
        context.addError(
          `规则集「${label}」${position}的目标字段不存在：${item.variable.trim()}`,
          { stepId: step.id, branchId: branch.id, field: 'assignments' },
        );
      } else {
        const descriptor = descriptorsByPath.get(item.variable.trim());
        if (descriptor && !descriptor.permissionable) {
          context.addError(
            `规则集「${label}」${position}的目标字段不可赋值：${item.variable.trim()}`,
            { stepId: step.id, branchId: branch.id, field: 'assignments' },
          );
        }
      }
      if (!item.expression.trim()) {
        context.addError(`规则集「${label}」${position}缺少表达式`, {
          stepId: step.id,
          branchId: branch.id,
          field: 'assignments',
        });
      } else {
        const expressionError = validateAssignmentExpression(item.expression);
        if (expressionError) {
          context.addError(
            `规则集「${label}」${position}表达式错误：${expressionError}`,
            { stepId: step.id, branchId: branch.id, field: 'assignments' },
          );
        }
      }
    });
  });
}

/** 单条分支条件校验：DSL 语法、AST 比较与描述符一致性、重复条件告警。 */
export function validateBranchRule(
  step: BranchStep,
  branch: Branch,
  branchIndex: number,
  conditions: Set<string>,
  context: ValidationContext,
): void {
  if (branch.steps.length === 0) {
    context.addError(`第 ${branchIndex + 1} 条分支不能为空`, {
      stepId: step.id,
      branchId: branch.id,
      field: 'branch',
    });
  }
  const conditionError = validateConditionDsl(branch.condition);
  if (conditionError) {
    context.addError(
      `第 ${branchIndex + 1} 条分支条件错误：${conditionError}`,
      { stepId: step.id, branchId: branch.id, field: 'condition' },
    );
  }
  const decoded = decodeConditionAst(branch.condition);
  if (decoded.ast) {
    walkConditionAst(decoded.ast, (comparison) => {
      const error = validateComparison(comparison, context);
      if (error) {
        context.addError(`第 ${branchIndex + 1} 条分支条件错误：${error}`, {
          stepId: step.id,
          branchId: branch.id,
          field: 'condition',
        });
      }
    });
  }
  const conditionKey = (branch.condition ?? '').trim();
  if (!conditionKey) return;
  if (conditions.has(conditionKey)) {
    context.addWarning(
      `第 ${branchIndex + 1} 条分支条件重复：${conditionKey}`,
      {
        stepId: step.id,
        branchId: branch.id,
        field: 'condition',
      },
    );
  }
  conditions.add(conditionKey);
}

/** AST 比较与描述符的字段、运算符、类型、静态选项一致性校验。 */
export function validateComparison(
  comparison: ConditionCompareAst,
  context: ValidationContext,
): null | string {
  const { descriptorsByPath, hasFieldCatalog } = context;
  const path = parseConditionPath(comparison.field);
  if (!path) return '条件字段路径非法';
  if (path.root !== 'formData') {
    if (path.segments.length > 0) return '条件字段路径非法';
    const descriptor = SYSTEM_VARIABLE_DESCRIPTORS.find(
      (item) => item.path === comparison.field,
    );
    if (!descriptor) return `系统变量不存在：${comparison.field}`;
    return validateDescriptorComparison(
      comparison.field,
      comparison,
      descriptor,
    );
  }
  if (!hasFieldCatalog) return null;
  const fieldPath = path.segments
    .map((segment) =>
      segment.kind === 'key' ? segment.key : `[${segment.index}]`,
    )
    .reduce<string>(
      (result, segment) =>
        segment.startsWith('[')
          ? `${result}${segment}`
          : result
            ? `${result}.${segment}`
            : segment,
      '',
    );
  const descriptor = descriptorsByPath.get(fieldPath);
  if (!descriptor) return `字段未声明：${comparison.field}`;
  return validateDescriptorComparison(fieldPath, comparison, descriptor);
}

function validateDescriptorComparison(
  fieldPath: string,
  comparison: ConditionCompareAst,
  descriptor: WorkflowFieldDescriptor,
): null | string {
  if (!descriptor.conditionable) {
    return descriptor.unsupportedReason ?? `字段 ${fieldPath} 不支持条件`;
  }
  if (!descriptor.allowedOperators.includes(comparison.operator)) {
    return `字段 ${fieldPath} 不支持运算符 ${comparison.operator}`;
  }
  const values = Array.isArray(comparison.value)
    ? comparison.value
    : [comparison.value];
  if (values.some((value) => !matchesDescriptorValue(value, descriptor))) {
    return `字段 ${fieldPath} 的比较值类型或形状不匹配`;
  }
  if (descriptor.options?.length) {
    const invalid = values.some(
      (value) =>
        value !== null &&
        !descriptor.options?.some(
          (option) => option.value === value && !option.disabled,
        ),
    );
    if (invalid) return `字段 ${fieldPath} 的比较值不在有效静态选项中`;
  }
  return null;
}

function matchesDescriptorValue(
  value: unknown,
  descriptor: WorkflowFieldDescriptor,
): boolean {
  switch (descriptor.valueType) {
    case 'boolean':
      return typeof value === 'boolean';
    case 'date':
    case 'datetime':
    case 'dept':
    case 'string':
    case 'user':
      return typeof value === 'string';
    case 'number':
      return typeof value === 'number' && Number.isFinite(value);
    default:
      return false;
  }
}
