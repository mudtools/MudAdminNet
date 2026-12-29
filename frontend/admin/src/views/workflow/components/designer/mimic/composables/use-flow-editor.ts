import type {
  ApprovalStep,
  Branch,
  BranchStep,
  FlowApplicant,
  FlowDocument,
  FlowIssue,
  FlowStep,
  InsertKind,
  Selection,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import type { ComputedRef, InjectionKey, Ref } from 'vue';

import type { CommitOptions } from './use-flow-document';

import { inject, provide } from 'vue';

import {
  createApprovalStep,
  createBranch,
  createBranchStep,
  createDecisionBranchStep,
} from '@mud/workflow/core';

export interface FlowEditorContext {
  commit: (
    mutator: (draft: FlowDocument) => void,
    options?: CommitOptions,
  ) => void;
  disabled: boolean;
  document: Ref<FlowDocument>;
  errors: ComputedRef<Map<string, string[]>>;
  /** 当前绑定表单的统一字段描述符目录。 */
  fieldDescriptors: Ref<readonly WorkflowFieldDescriptor[] | undefined>;
  issues: ComputedRef<FlowIssue[]>;
  nameMap: Ref<Record<string, string>>;
  selection: Ref<Selection>;
  select: (selection: Selection) => void;
  insert: (parentId: string, index: number, kind: InsertKind) => void;
  remove: (id: string) => void;
  duplicate: (id: string) => void;
  move: (parentId: string, from: number, to: number) => void;
  rename: (id: string, name: string) => void;
  renameCode: (oldCode: string, newCode: string) => void;
  updateApproval: (id: string, patch: Partial<ApprovalStep>) => void;
  updateApplicant: (patch: Partial<FlowApplicant>) => void;
  addBranch: (stepId: string) => void;
  addDefaultBranch: (stepId: string) => void;
  moveBranch: (branchId: string, delta: number) => void;
  removeCondition: (branchId: string) => void;
  updateBranch: (branchId: string, patch: Partial<Branch>) => void;
  notify?: (message: string) => void;
  /** 打开某节点的办理人选择器（可选页签） */
  openHandlerPicker?: (nodeId: string, tab?: string) => void;
  /** 打开属性面板（移动端 Sheet） */
  openPanel?: () => void;
  /** 关闭属性面板 */
  closePanel?: () => void;
  /**
   * 选中后按断点决定是否弹属性面板：窄屏自动打开抽屉，桌面端属性面板常驻右侧不处理。
   * 画布卡片只负责选择时调用它，避免卡片内各自重复判断断点。
   */
  openPanelOnSelect?: () => void;
}

export const FLOW_EDITOR_KEY: InjectionKey<FlowEditorContext> =
  Symbol('flow-editor');

export function provideFlowEditor(context: FlowEditorContext): void {
  provide(FLOW_EDITOR_KEY, context);
}

export function useFlowEditor(): FlowEditorContext {
  const context = inject(FLOW_EDITOR_KEY);
  if (!context) {
    throw new Error('useFlowEditor must be used within MimicDesigner');
  }
  return context;
}

/** 获取某个父容器（root 或分支行）的步骤列表 */
export function resolveSteps(
  document: FlowDocument,
  parentId: string,
): FlowStep[] | null {
  if (parentId === 'root') return document.steps;
  const branch = findBranchById(document.steps, parentId);
  return branch?.steps ?? null;
}

export function findBranchById(
  steps: FlowStep[],
  branchId: string,
): Branch | null {
  for (const step of steps) {
    if (step.kind !== 'branch') continue;
    for (const branch of step.branches) {
      if (branch.id === branchId) return branch;
      const nested = findBranchById(branch.steps, branchId);
      if (nested) return nested;
    }
  }
  return null;
}

export function findApprovalStep(
  steps: FlowStep[],
  id: string,
): ApprovalStep | null {
  for (const step of steps) {
    if (step.kind === 'approval' && step.id === id) return step;
    if (step.kind === 'branch') {
      for (const branch of step.branches) {
        const found = findApprovalStep(branch.steps, id);
        if (found) return found;
      }
    }
  }
  return null;
}

export function findStep(steps: FlowStep[], id: string): FlowStep | null {
  for (const step of steps) {
    if (step.id === id) return step;
    if (step.kind === 'branch') {
      for (const branch of step.branches) {
        const found = findStep(branch.steps, id);
        if (found) return found;
      }
    }
  }
  return null;
}

export function findParentSteps(
  steps: FlowStep[],
  id: string,
): FlowStep[] | null {
  if (steps.some((step) => step.id === id)) return steps;
  for (const step of steps) {
    if (step.kind !== 'branch') continue;
    for (const branch of step.branches) {
      const found = findParentSteps(branch.steps, id);
      if (found) return found;
    }
  }
  return null;
}

export function findBranchParent(
  steps: FlowStep[],
  branchId: string,
): null | { branch: Branch; host: BranchStep; index: number } {
  for (const step of steps) {
    if (step.kind !== 'branch') continue;
    const index = step.branches.findIndex((branch) => branch.id === branchId);
    const branch = step.branches[index];
    if (index >= 0 && branch) {
      return { branch, index, host: step };
    }
    for (const branch of step.branches) {
      const found = findBranchParent(branch.steps, branchId);
      if (found) return found;
    }
  }
  return null;
}

export {
  createApprovalStep,
  createBranch,
  createBranchStep,
  createDecisionBranchStep,
};
