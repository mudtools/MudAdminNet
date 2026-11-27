import type { Selection } from '@mud/workflow/core';

import type { Ref } from 'vue';

import { ref } from 'vue';

export function useFlowSelection() {
  const selection: Ref<Selection> = ref({ type: 'flow' });

  function select(next: Selection): void {
    selection.value = next;
  }

  function clear(): void {
    selection.value = { type: 'flow' };
  }

  function isSelected(type: Selection['type'], id?: string): boolean {
    const current = selection.value;
    if (current.type !== type) return false;
    if (type === 'step' && current.type === 'step') return current.id === id;
    if (type === 'branch' && current.type === 'branch')
      return current.id === id;
    if (type === 'condition' && current.type === 'condition') {
      return current.branchId === id;
    }
    return true;
  }

  return { clear, isSelected, select, selection };
}
