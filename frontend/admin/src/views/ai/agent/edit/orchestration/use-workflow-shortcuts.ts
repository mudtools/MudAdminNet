import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { onActivated, onBeforeUnmount, onDeactivated, onMounted } from 'vue';

import {
  deleteWorkflowSelection,
  isTypingElement,
} from './workflow-canvas-ops';

interface WorkflowHistoryActions {
  redo: () => void;
  undo: () => void;
}

export function useWorkflowShortcuts(
  editor: WorkflowEditorApi,
  history: WorkflowHistoryActions,
) {
  function onKeydown(event: KeyboardEvent) {
    if (isTypingElement(event.target)) {
      return;
    }
    const key = event.key.toLowerCase();
    const hasSelection =
      editor.selectedEdgeIndex.value >= 0 || Boolean(editor.selectedNode.value);
    if (key === 'delete' || key === 'backspace') {
      if (hasSelection) {
        event.preventDefault();
        deleteWorkflowSelection(editor);
      }
      return;
    }
    if ((event.ctrlKey || event.metaKey) && key === 'z') {
      event.preventDefault();
      if (event.shiftKey) {
        history.redo();
      } else {
        history.undo();
      }
    } else if ((event.ctrlKey || event.metaKey) && key === 'y') {
      event.preventDefault();
      history.redo();
    }
  }

  function activate() {
    window.addEventListener('keydown', onKeydown);
  }

  function deactivate() {
    window.removeEventListener('keydown', onKeydown);
  }

  // KeepAlive 停用页不再响应全局快捷键；非缓存场景由挂载/卸载兜底
  onMounted(activate);
  onActivated(activate);
  onDeactivated(deactivate);
  onBeforeUnmount(deactivate);
}
