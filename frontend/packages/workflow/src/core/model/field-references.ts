/** 字段引用扫描：条件 / 规则集赋值 / 节点字段权限的唯一来源，供对照侧栏与失效修复复用。 */

import type { Branch, BranchStep, FlowDocument, FlowStep } from './types.js';

import { decodeConditionAst, walkConditionAst } from '../condition-ast.js';
import { conditionFormFieldPath } from '../condition-path.js';
import {
  FIELD_PERMISSION_EXT_CODE,
  parseFieldPermissions,
} from './field-permission.js';
import { SYSTEM_VARIABLES } from './variables.js';

export type FieldReferenceKind = 'assignment' | 'condition' | 'permission';

/** 一条表单字段引用；field 为归一化表单路径，系统变量不参与字段目录工具。 */
export interface FieldReference {
  branchId?: string;
  field: string;
  kind: FieldReferenceKind;
  stepId: string;
}

const SYSTEM_VARIABLE_SET = new Set(SYSTEM_VARIABLES.map((item) => item.value));

/** 汇总文档内全部表单字段引用；只读遍历，不改文档。 */
export function collectFieldReferences(
  document: FlowDocument,
): FieldReference[] {
  const references: FieldReference[] = [];
  for (const step of document.steps) {
    collectStepReferences(step, references);
  }
  return references;
}

function collectStepReferences(
  step: FlowStep,
  references: FieldReference[],
): void {
  if (step.kind === 'branch') {
    for (const branch of step.branches) {
      collectBranchReferences(step, branch, references);
      for (const child of branch.steps) {
        collectStepReferences(child, references);
      }
    }
    return;
  }
  for (const row of parseFieldPermissions(
    step.ext?.[FIELD_PERMISSION_EXT_CODE],
  )) {
    push(references, row.field, 'permission', step.id);
  }
}

function collectBranchReferences(
  step: BranchStep,
  branch: Branch,
  references: FieldReference[],
): void {
  const decoded = decodeConditionAst(branch.condition);
  if (decoded.ast) {
    walkConditionAst(decoded.ast, (comparison) => {
      const field = conditionFormFieldPath(comparison.field);
      if (field) {
        push(references, field, 'condition', step.id, branch.id);
      }
    });
  }
  for (const assignment of branch.assignments ?? []) {
    const field = assignment.variable.trim();
    // 系统变量是显式目录，不是表单字段，删除/映射不应把它们当失效字段处理。
    if (field && !SYSTEM_VARIABLE_SET.has(field)) {
      push(references, field, 'assignment', step.id, branch.id);
    }
  }
}

function push(
  references: FieldReference[],
  field: string,
  kind: FieldReferenceKind,
  stepId: string,
  branchId?: string,
): void {
  const normalized = field.trim();
  if (!normalized) return;
  references.push({
    ...(branchId ? { branchId } : {}),
    field: normalized,
    kind,
    stepId,
  });
}
