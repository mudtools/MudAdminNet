import type { WorkflowEditorApi } from '../../../composables/workflow-editor-types';

import { mount } from '@vue/test-utils';
import { computed, defineComponent, h, KeepAlive, nextTick, ref } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { useWorkflowShortcuts } from '../use-workflow-shortcuts';

function createHarness() {
  const editor = {
    removeEdge: vi.fn(),
    removeNode: vi.fn(),
    selectedEdgeIndex: ref(-1),
    selectedNode: computed(() => undefined),
  } as unknown as WorkflowEditorApi;
  const history = { redo: vi.fn(), undo: vi.fn() };
  const Inner = defineComponent({
    name: 'ShortcutInner',
    setup() {
      useWorkflowShortcuts(editor, history);
      return () => null;
    },
  });
  const show = ref(true);
  const Host = defineComponent({
    setup() {
      return () => h(KeepAlive, {}, [show.value ? h(Inner) : null]);
    },
  });
  mount(Host);
  return { history, show };
}

function pressUndo() {
  window.dispatchEvent(
    new KeyboardEvent('keydown', { ctrlKey: true, key: 'z' }),
  );
}

describe('编排工作区快捷键激活态', () => {
  it('停用页面不再响应全局快捷键，重新激活后恢复', async () => {
    const { history, show } = createHarness();

    pressUndo();
    expect(history.undo).toHaveBeenCalledTimes(1);

    show.value = false;
    await nextTick();
    pressUndo();
    expect(history.undo).toHaveBeenCalledTimes(1);

    show.value = true;
    await nextTick();
    pressUndo();
    expect(history.undo).toHaveBeenCalledTimes(2);
  });
});
