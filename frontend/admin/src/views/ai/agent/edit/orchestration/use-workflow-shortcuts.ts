import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { onBeforeUnmount, onMounted } from 'vue';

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

  onMounted(() => window.addEventListener('keydown', onKeydown));
  onBeforeUnmount(() => window.removeEventListener('keydown', onKeydown));
}
