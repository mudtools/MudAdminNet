import type { FlowDocument, Selection } from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import type { FlowStructure } from './use-flow-structure';

import { ref } from 'vue';

import { findBranchParent, findParentSteps, findStep } from './use-flow-editor';

export interface FlowClipboardDeps {
  commit: (
    mutator: (draft: FlowDocument) => void,
    options?: { historyKey?: string },
  ) => void;
  disabled: ComputedRef<boolean>;
  document: Ref<FlowDocument>;
  notify: (message: string) => void;
  select: (selection: Selection) => void;
  selection: Ref<Selection>;
  structure: Pick<
    FlowStructure,
    | 'duplicate'
    | 'normalizeContinuation'
    | 'regenerateStep'
    | 'remove'
    | 'removeCondition'
  >;
  t: (key: string, args?: Record<string, unknown>) => string;
}

export function useFlowClipboard(deps: FlowClipboardDeps) {
  const {
    commit,
    disabled,
    document,
    notify,
    select,
    selection,
    structure,
    t,
  } = deps;
  const clipboard = ref<FlowDocument['steps'][number] | null>(null);

  function copySelected() {
    const current = selection.value;
    if (current.type !== 'step' && current.type !== 'branch') {
      notify(t('pages.workflow.mimic.designer.copyNeedSelect'));
      return;
    }
    const step = findStep(document.value.steps, current.id);
    if (!step) return;
    clipboard.value = JSON.parse(JSON.stringify(step));
    notify(t('pages.workflow.mimic.designer.copied'));
  }

  function pasteClipboard() {
    if (disabled.value) return;
    const source = clipboard.value;
    if (!source) {
      notify(t('pages.workflow.mimic.designer.clipboardEmpty'));
      return;
    }
    const current = selection.value;
    const pending: FlowDocument['steps'] = [];
    commit((draft) => {
      let list: FlowDocument['steps'] | null = null;
      let index = 0;
      if (current.type === 'step') {
        list = findParentSteps(draft.steps, current.id);
        if (list) {
          index = list.findIndex((item) => item.id === current.id) + 1;
        }
      } else if (current.type === 'condition') {
        const row = findBranchParent(draft.steps, current.branchId);
        if (row) {
          list = row.branch.steps;
          index = list.length;
        }
      }
      if (!list) {
        list = draft.steps;
        index = list.length;
      }
      const clone = structure.regenerateStep(source, t);
      pending.push(clone);
      list.splice(index, 0, clone);
      structure.normalizeContinuation(draft.steps, draft.endCode || 'end');
    });
    const inserted = pending[0];
    if (inserted) {
      select(
        inserted.kind === 'approval'
          ? { type: 'step', id: inserted.id }
          : { type: 'branch', id: inserted.id },
      );
    }
  }

  function duplicateSelected() {
    const current = selection.value;
    if (current.type !== 'step') {
      notify(t('pages.workflow.mimic.designer.duplicateNeedApproval'));
      return;
    }
    structure.duplicate(current.id);
  }

  function removeSelected() {
    const current = selection.value;
    if (current.type === 'step' || current.type === 'branch') {
      structure.remove(current.id);
    } else if (current.type === 'condition') {
      structure.removeCondition(current.branchId);
    }
  }

  return {
    clipboard,
    copySelected,
    duplicateSelected,
    pasteClipboard,
    removeSelected,
  };
}
