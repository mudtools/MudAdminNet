import type { AiWorkflowDsl } from '@mud/contracts/ai';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

/** 画布撤销/重做：只对编排 DSL 做快照栈，不改草稿其余字段，也不参与语义哈希计算 */
export function useWorkflowHistory(
  getWorkflow: () => AiWorkflowDsl | null,
  setWorkflow: (dsl: AiWorkflowDsl | null) => void,
) {
  const past = ref<string[]>([]);
  const future = ref<string[]>([]);
  let timer: ReturnType<typeof setTimeout> | undefined;
  let lastSerialized = '';
  let restoring = false;

  const serialize = () => (getWorkflow() ? JSON.stringify(getWorkflow()) : '');

  lastSerialized = serialize();

  function clearTimer() {
    if (timer !== undefined) {
      clearTimeout(timer);
      timer = undefined;
    }
  }

  function commitNow() {
    clearTimer();
    const current = serialize();
    if (current === lastSerialized) {
      return;
    }
    if (lastSerialized) {
      past.value = [...past.value.slice(-49), lastSerialized];
    }
    lastSerialized = current;
    future.value = [];
  }

  function reset() {
    clearTimer();
    past.value = [];
    future.value = [];
    lastSerialized = serialize();
  }

  watch(
    getWorkflow,
    () => {
      if (restoring) {
        return;
      }
      clearTimer();
      timer = setTimeout(commitNow, 400);
    },
    { deep: true },
  );

  function applySnapshot(snapshot: string) {
    restoring = true;
    try {
      setWorkflow(JSON.parse(snapshot) as AiWorkflowDsl);
      lastSerialized = snapshot;
    } finally {
      restoring = false;
    }
  }

  function undo() {
    commitNow();
    const previous = past.value.pop();
    if (!previous) {
      return;
    }
    future.value = [serialize(), ...future.value.slice(0, 49)];
    applySnapshot(previous);
  }

  function redo() {
    const [next, ...rest] = future.value;
    if (!next) {
      return;
    }
    past.value = [...past.value.slice(-49), serialize()];
    future.value = rest;
    applySnapshot(next);
  }

  const canUndo = computed(() => past.value.length > 0);
  const canRedo = computed(() => future.value.length > 0);

  onBeforeUnmount(clearTimer);

  return { canRedo, canUndo, commitNow, redo, reset, undo };
}
