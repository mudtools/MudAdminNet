import type {
  ApprovalStep,
  Branch,
  FlowDocument,
  FlowStep,
  InsertKind,
  Selection,
} from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import type { CommitOptions } from './use-flow-document';

import {
  createBranch,
  createBranchStep,
  createDecisionBranchStep,
  createNodeStep,
} from '@mud/workflow/core';

import {
  collectCodes,
  isDefaultBranch,
  normalizeContinuation,
  regenerateStep,
  walkApprovals,
} from './flow-step-utils';
import {
  findApprovalStep,
  findBranchParent,
  findParentSteps,
  findStep,
  resolveSteps,
} from './use-flow-editor';

export interface FlowStructureDeps {
  commit: (
    mutator: (draft: FlowDocument) => void,
    options?: CommitOptions,
  ) => void;
  disabled: ComputedRef<boolean>;
  document: Ref<FlowDocument>;
  notify: (message: string) => void;
  select: (selection: Selection) => void;
  selection: Ref<Selection>;
  t: (key: string, args?: Record<string, unknown>) => string;
}

export function useFlowStructure(deps: FlowStructureDeps) {
  const { commit, disabled, document, notify, select, selection, t } = deps;

  function insert(parentId: string, index: number, kind: InsertKind): void {
    if (disabled.value) return;
    const step: FlowStep =
      kind === 'decision'
        ? createDecisionBranchStep()
        : kind === 'serial' || kind === 'parallel' || kind === 'inclusive'
          ? createBranchStep(kind)
          : createNodeStep(kind);
    commit((draft) => {
      const list = resolveSteps(draft, parentId);
      if (!list) return;
      list.splice(Math.max(0, Math.min(index, list.length)), 0, step);
      normalizeContinuation(draft.steps, draft.endCode || 'end');
    });
    select(
      step.kind === 'approval'
        ? { type: 'step', id: step.id }
        : { type: 'branch', id: step.id },
    );
  }

  function remove(id: string): void {
    if (disabled.value) return;
    commit((draft) => {
      const list = findParentSteps(draft.steps, id);
      if (!list) return;
      const index = list.findIndex((step) => step.id === id);
      if (index >= 0) list.splice(index, 1);
      normalizeContinuation(draft.steps, draft.endCode || 'end');
    });
    select({ type: 'flow' });
  }

  function duplicate(id: string): void {
    if (disabled.value) return;
    commit((draft) => {
      const list = findParentSteps(draft.steps, id);
      if (!list) return;
      const index = list.findIndex((step) => step.id === id);
      const source = list[index];
      if (index < 0 || !source) return;
      list.splice(index + 1, 0, regenerateStep(source, t));
      normalizeContinuation(draft.steps, draft.endCode || 'end');
    });
  }

  function move(parentId: string, from: number, to: number): void {
    if (disabled.value) return;
    commit((draft) => {
      const list = resolveSteps(draft, parentId);
      if (!list) return;
      if (
        from < 0 ||
        to < 0 ||
        from >= list.length ||
        to >= list.length ||
        from === to
      ) {
        return;
      }
      const [step] = list.splice(from, 1);
      if (step) list.splice(to, 0, step);
      normalizeContinuation(draft.steps, draft.endCode || 'end');
    });
  }

  function rename(id: string, name: string): void {
    if (disabled.value) return;
    commit(
      (draft) => {
        const step = findApprovalStep(draft.steps, id);
        if (step) step.name = name;
      },
      { historyKey: `rename.${id}` },
    );
  }

  function renameCode(oldCode: string, newCode: string): void {
    if (disabled.value || oldCode === newCode) return;
    const exists = collectCodes(document.value.steps).includes(newCode);
    if (exists) {
      notify(t('pages.workflow.mimic.designer.codeExists', { code: newCode }));
      return;
    }
    commit((draft) => {
      const step = findApprovalStep(draft.steps, oldCode);
      if (!step) return;
      step.id = newCode;
      walkApprovals(draft.steps, (item) => {
        if (item.rejectTo === oldCode) item.rejectTo = newCode;
      });
    });
    if (selection.value.type === 'step' && selection.value.id === oldCode) {
      select({ type: 'step', id: newCode });
    }
  }

  function updateApproval(id: string, patch: Partial<ApprovalStep>): void {
    if (disabled.value) return;
    commit((draft) => {
      const step = findApprovalStep(draft.steps, id);
      if (step) Object.assign(step, patch);
    });
  }

  function updateApplicant(patch: Partial<FlowDocument['applicant']>): void {
    if (disabled.value) return;
    commit((draft) => {
      Object.assign(draft.applicant, patch);
    });
  }

  function addBranch(stepId: string): void {
    if (disabled.value) return;
    let newBranchId = '';
    let newBranchIndex = 0;
    commit((draft) => {
      const step = findStep(draft.steps, stepId);
      if (!step || step.kind !== 'branch') return;
      const branch = createBranch(step.gateway, step.branches.length);
      if (step.gateway === 'serial') {
        // 新条件默认插在默认条件/else 之前，并给出待填条件，触发字段级校验
        branch.condition = 'eq@@|';
        const defaultIndex = step.branches.findIndex(isDefaultBranch);
        const insertAt =
          defaultIndex >= 0 ? defaultIndex : step.branches.length;
        if (step.decision)
          branch.name = t('pages.workflow.mimic.designer.ruleName', {
            index: insertAt + 1,
          });
        step.branches.splice(insertAt, 0, branch);
        newBranchIndex = insertAt;
      } else {
        step.branches.push(branch);
        newBranchIndex = step.branches.length - 1;
      }
      newBranchId = branch.id;
    });
    if (newBranchId) {
      select({
        type: 'condition',
        branchId: newBranchId,
        branchIndex: newBranchIndex,
      });
    }
  }

  function addDefaultBranch(stepId: string): void {
    if (disabled.value) return;
    let newBranchId = '';
    let newBranchIndex = 0;
    commit((draft) => {
      const step = findStep(draft.steps, stepId);
      if (
        !step ||
        step.kind !== 'branch' ||
        step.gateway !== 'serial' ||
        step.decision ||
        step.branches.some(isDefaultBranch)
      ) {
        return;
      }
      const branch = createBranch('serial', step.branches.length);
      branch.name = t('pages.workflow.mimic.designer.elseBranchName');
      branch.condition = '';
      step.branches.push(branch);
      newBranchId = branch.id;
      newBranchIndex = step.branches.length - 1;
    });
    if (newBranchId) {
      select({
        type: 'condition',
        branchId: newBranchId,
        branchIndex: newBranchIndex,
      });
    }
  }

  function moveBranch(branchId: string, delta: number): void {
    if (disabled.value) return;
    commit((draft) => {
      const row = findBranchParent(draft.steps, branchId);
      if (!row) return;
      const branch = row.host.branches[row.index];
      if (!branch || isDefaultBranch(branch)) return;
      const next = row.index + delta;
      if (next < 0 || next >= row.host.branches.length) return;
      const target = row.host.branches[next];
      if (!target || isDefaultBranch(target)) return;
      const [moved] = row.host.branches.splice(row.index, 1);
      if (moved) row.host.branches.splice(next, 0, moved);
    });
  }

  function removeCondition(branchId: string): void {
    if (disabled.value) return;
    let degraded = false;
    commit((draft) => {
      const row = findBranchParent(draft.steps, branchId);
      if (!row) return;
      if (row.host.branches.length <= 2) {
        const remaining = row.host.branches.find(
          (branch) => branch.id !== branchId,
        );
        if (!remaining) return;
        const parentList = findParentSteps(draft.steps, row.host.id);
        if (!parentList) return;
        const index = parentList.indexOf(row.host);
        if (index < 0) return;
        parentList.splice(index, 1, ...remaining.steps);
        degraded = true;
        normalizeContinuation(draft.steps, draft.endCode || 'end');
        return;
      }
      row.host.branches.splice(row.index, 1);
      normalizeContinuation(draft.steps, draft.endCode || 'end');
    });
    if (degraded) {
      notify(t('pages.workflow.mimic.designer.branchDegraded'));
    }
    select({ type: 'flow' });
  }

  function updateBranch(branchId: string, patch: Partial<Branch>): void {
    if (disabled.value) return;
    commit((draft) => {
      const row = findBranchParent(draft.steps, branchId);
      if (row) Object.assign(row.branch, patch);
    });
  }

  return {
    addBranch,
    addDefaultBranch,
    collectCodes,
    duplicate,
    insert,
    isDefaultBranch,
    move,
    moveBranch,
    normalizeContinuation,
    regenerateStep,
    remove,
    removeCondition,
    rename,
    renameCode,
    updateApplicant,
    updateApproval,
    updateBranch,
    walkApprovals,
  };
}

export type FlowStructure = ReturnType<typeof useFlowStructure>;
