import type { FlowDocument } from '@mud/workflow/core';

import type { Ref } from 'vue';

import { computed, ref } from 'vue';

import { cloneDocument, createEmptyDocument } from '@mud/workflow/core';

export interface CommitOptions {
  /** 同一 historyKey 在 mergeMs 内合并为一条历史（连续输入） */
  historyKey?: string;
  mergeMs?: number;
}

const HISTORY_LIMIT = 50;
const DEFAULT_MERGE_MS = 300;

/**
 * 页面级文档状态：撤销/重做、脏标记。
 *
 * 所有编辑必须经 `commit`，避免组件内 watch 回写导致历史与脏标记不一致。
 */
export function useFlowDocument(initial?: FlowDocument) {
  const document: Ref<FlowDocument> = ref(
    initial ? cloneDocument(initial) : createEmptyDocument(),
  );
  const savedSnapshot = ref<string>(snapshot(document.value));
  const lastSavedAt = ref<Date | null>(null);
  const past = ref<string[]>([]);
  const future = ref<string[]>([]);

  let lastKey = '';
  let lastAt = 0;

  function snapshot(value: FlowDocument): string {
    return JSON.stringify(value);
  }

  function load(
    next: FlowDocument,
    options: { markSaved?: boolean } = {},
  ): void {
    document.value = cloneDocument(next);
    past.value = [];
    future.value = [];
    resetMerge();
    if (options.markSaved !== false) markSaved();
  }

  function commit(
    mutator: (draft: FlowDocument) => void,
    options: CommitOptions = {},
  ): void {
    const key = options.historyKey ?? '';
    const now = Date.now();
    const merging =
      key !== '' &&
      key === lastKey &&
      now - lastAt < (options.mergeMs ?? DEFAULT_MERGE_MS);

    if (!merging) {
      past.value.push(snapshot(document.value));
      if (past.value.length > HISTORY_LIMIT) past.value.shift();
      future.value = [];
    }

    mutator(document.value);
    lastKey = key;
    lastAt = now;
  }

  function undo(): void {
    const previous = past.value.pop();
    if (!previous) return;
    future.value.push(snapshot(document.value));
    document.value = JSON.parse(previous) as FlowDocument;
    resetMerge();
  }

  function redo(): void {
    const next = future.value.pop();
    if (!next) return;
    past.value.push(snapshot(document.value));
    document.value = JSON.parse(next) as FlowDocument;
    resetMerge();
  }

  function markSaved(): void {
    savedSnapshot.value = snapshot(document.value);
    lastSavedAt.value = new Date();
    past.value = [];
    future.value = [];
    resetMerge();
  }

  function resetMerge(): void {
    lastKey = '';
    lastAt = 0;
  }

  const dirty = computed(
    () => snapshot(document.value) !== savedSnapshot.value,
  );

  return {
    canRedo: computed(() => future.value.length > 0),
    canUndo: computed(() => past.value.length > 0),
    commit,
    dirty,
    document,
    lastSavedAt,
    load,
    markSaved,
    redo,
    /** 当前文档 JSON 快照（本地草稿用） */
    snapshot: () => snapshot(document.value),
    undo,
  };
}
