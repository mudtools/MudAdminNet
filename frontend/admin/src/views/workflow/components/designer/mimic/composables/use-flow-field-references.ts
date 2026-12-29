import type {
  Branch,
  BranchStep,
  ConditionAst,
  FieldReference,
  FlowDocument,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import { computed, ref } from 'vue';

import {
  buildFieldPermissionMap,
  collectFieldReferences,
  conditionFormFieldPath,
  decodeConditionAst,
  FIELD_PERMISSION_EXT_CODE,
  formDataPath,
  parseFieldPermissions,
  serializeConditionAst,
  walkConditionAst,
} from '@mud/workflow/core';

import { findApprovalStep, findBranchById, findStep } from './use-flow-editor';

export interface FieldUsageEntry {
  assignments: string[];
  conditions: string[];
  permissions: string[];
}

export interface FieldReferenceDeps {
  commit: (
    mutator: (draft: FlowDocument) => void,
    options?: { historyKey?: string },
  ) => void;
  disabled?: ComputedRef<boolean>;
  document: Ref<FlowDocument>;
  fieldDescriptors: Ref<readonly WorkflowFieldDescriptor[] | undefined>;
}

const HISTORY_KEY = 'flow.fieldRefs';

/** 字段引用派生与修复动作：WP4 对照栏与 WP5 失效修复共用同一扫描结果。 */
export function useFlowFieldReferences(deps: FieldReferenceDeps) {
  const { commit, disabled, document, fieldDescriptors } = deps;

  /** fieldPath -> 引用它的节点；同一节点多处引用只计一次。 */
  const fieldUsage = computed<Record<string, FieldUsageEntry>>(() => {
    const usage: Record<string, FieldUsageEntry> = {};
    for (const reference of collectFieldReferences(document.value)) {
      const entry = (usage[reference.field] ??= {
        assignments: [],
        conditions: [],
        permissions: [],
      });
      const key = `${reference.kind}s` as keyof FieldUsageEntry;
      if (!entry[key].includes(reference.stepId)) {
        entry[key].push(reference.stepId);
      }
    }
    return usage;
  });

  /** 目录就绪（含空目录）时，未声明的引用即失效引用；未就绪时返回空列表避免误报。 */
  const staleFieldRefs = computed<FieldReference[]>(() => {
    const descriptors = fieldDescriptors.value;
    if (descriptors === undefined) return [];
    const declared = new Set(descriptors.map((item) => item.path));
    const seen = new Set<string>();
    return collectFieldReferences(document.value).filter((reference) => {
      const identity = `${reference.stepId}/${reference.branchId ?? ''}/${reference.kind}/${reference.field}`;
      if (declared.has(reference.field) || seen.has(identity)) return false;
      seen.add(identity);
      return true;
    });
  });

  /** R-F：映射候选按用途过滤能力标记，避免把不可条件/不可授权字段作为目标。 */
  const mappingCandidates = computed(
    () =>
      fieldDescriptors.value?.filter(
        (item) => item.conditionable || item.permissionable,
      ) ?? [],
  );

  /** 点击对照栏字段时给出首个引用节点，供画布选中并滚动定位（WP4）。 */
  function usageAnchorStepId(field: string): null | string {
    const entry = fieldUsage.value[field];
    if (!entry) return null;
    return (
      entry.conditions[0] ??
      entry.permissions[0] ??
      entry.assignments[0] ??
      null
    );
  }

  /** 对照栏选中态与定位共用：返回锚点的同时记录高亮字段。 */
  const fieldRailSelected = ref<null | string>(null);

  function selectField(field: string): null | string {
    fieldRailSelected.value = field;
    return usageAnchorStepId(field);
  }

  function mapFieldReference(reference: FieldReference, target: string): void {
    if (disabled?.value) return;
    if (!target || target === reference.field) return;
    commit(
      (draft) => {
        mutateReference(draft, reference, target);
      },
      { historyKey: `${HISTORY_KEY}.map` },
    );
  }

  function removeFieldReference(reference: FieldReference): void {
    if (disabled?.value) return;
    commit(
      (draft) => {
        mutateReference(draft, reference, null);
      },
      { historyKey: `${HISTORY_KEY}.remove` },
    );
  }

  /** 批量删除合并为单次提交，撤销一步即整体复原。 */
  function removeAllFieldReferences(
    references: readonly FieldReference[],
  ): void {
    if (disabled?.value) return;
    const snapshot = [...references];
    if (snapshot.length === 0) return;
    commit(
      (draft) => {
        for (const reference of snapshot) {
          mutateReference(draft, reference, null);
        }
      },
      { historyKey: `${HISTORY_KEY}.remove-all` },
    );
  }

  /** 节点/分支名称回显，供失效清单展示定位信息。 */
  function describeReference(reference: FieldReference): string {
    const step = findStep(document.value.steps, reference.stepId);
    const stepName = step?.name?.trim() || reference.stepId;
    if (!reference.branchId) return stepName;
    const branch = findBranchById(document.value.steps, reference.branchId);
    const branchName = branch?.name?.trim();
    return branchName ? `${stepName} / ${branchName}` : stepName;
  }

  return {
    describeReference,
    fieldRailSelected,
    fieldUsage,
    mappingCandidates,
    selectField,
    usageAnchorStepId,
    removeAllFieldReferences,
    removeFieldReference,
    mapFieldReference,
    staleFieldRefs,
  };
}

/** 定位引用并改写；target 为 null 表示删除该引用。 */
function mutateReference(
  draft: FlowDocument,
  reference: FieldReference,
  target: null | string,
): void {
  if (reference.kind === 'permission') {
    const step = findApprovalStep(draft.steps, reference.stepId);
    const raw = step?.ext?.[FIELD_PERMISSION_EXT_CODE];
    const rows = parseFieldPermissions(raw);
    const index = rows.findIndex((row) => row.field === reference.field);
    if (!step?.ext || index < 0) return;
    const [removed] = rows.splice(index, 1);
    if (target && removed) {
      rows.push({ field: target, mode: removed.mode });
    }
    step.ext[FIELD_PERMISSION_EXT_CODE] = JSON.stringify(
      buildFieldPermissionMap(rows),
    );
    return;
  }

  const step = findStep(draft.steps, reference.stepId);
  if (step?.kind !== 'branch') return;
  const branch = resolveBranch(step, reference);
  if (!branch) return;
  if (reference.kind === 'assignment') {
    const assignments = branch.assignments ?? [];
    const index = assignments.findIndex(
      (item) => item.variable.trim() === reference.field,
    );
    const current = assignments[index];
    if (!current) return;
    if (target) {
      current.variable = target;
    } else {
      assignments.splice(index, 1);
    }
    branch.assignments = assignments;
    return;
  }
  mutateBranchCondition(branch, reference.field, target);
}

function resolveBranch(
  step: BranchStep,
  reference: FieldReference,
): Branch | null {
  if (reference.branchId) {
    return (
      step.branches.find((branch) => branch.id === reference.branchId) ?? null
    );
  }
  return (
    step.branches.find((branch) => {
      if (
        (branch.assignments ?? []).some(
          (item) => item.variable.trim() === reference.field,
        )
      ) {
        return true;
      }
      const decoded = decodeConditionAst(branch.condition);
      if (!decoded.ast) return false;
      let matched = false;
      walkConditionAst(decoded.ast, (comparison) => {
        if (conditionFormFieldPath(comparison.field) === reference.field) {
          matched = true;
        }
      });
      return matched;
    }) ?? null
  );
}

function mutateBranchCondition(
  branch: Branch,
  field: string,
  target: null | string,
): void {
  const decoded = decodeConditionAst(branch.condition);
  if (!decoded.ast) return;
  const next = mapCondition(decoded.ast, field, target);
  branch.condition = next ? serializeConditionAst(next) : '';
}

/** 映射或删除 AST 中的目标字段引用；删空的分组上提子节点，根被删空返回 null。 */
function mapCondition(
  node: ConditionAst,
  field: string,
  target: null | string,
): ConditionAst | null {
  if (node.op === 'compare') {
    if (conditionFormFieldPath(node.field) !== field) return node;
    return target ? { ...node, field: formDataPath(target) } : null;
  }
  const children = node.children
    .map((child) => mapCondition(child, field, target))
    .filter((child): child is ConditionAst => child !== null);
  if (children.length === 0) return null;
  if (children.length === 1) return children[0] ?? null;
  return { children, op: node.op };
}
