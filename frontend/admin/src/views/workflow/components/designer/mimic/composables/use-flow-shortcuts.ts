import { onMounted, onUnmounted } from 'vue';

export interface FlowShortcutHandlers {
  redo?: () => void;
  remove?: () => void;
  save?: () => void;
  undo?: () => void;
}

function isEditableTarget(target: EventTarget | null): boolean {
  const element = target as HTMLElement | null;
  if (!element) return false;
  const tag = element.tagName;
  return (
    tag === 'INPUT' ||
    tag === 'SELECT' ||
    tag === 'TEXTAREA' ||
    element.isContentEditable
  );
}

/** 全局快捷键：Ctrl/Cmd+S 保存、Ctrl/Cmd+Z 撤销、Shift+Ctrl/Cmd+Z 重做、Delete 删除 */
export function useFlowShortcuts(handlers: FlowShortcutHandlers): void {
  function onKeydown(event: KeyboardEvent): void {
    const modifier = event.ctrlKey || event.metaKey;
    const key = event.key.toLowerCase();
    const editable = isEditableTarget(event.target);

    if (modifier && key === 's') {
      event.preventDefault();
      handlers.save?.();
      return;
    }
    if (editable) return;

    if (modifier && key === 'z') {
      event.preventDefault();
      if (event.shiftKey) handlers.redo?.();
      else handlers.undo?.();
      return;
    }
    if (modifier && key === 'y') {
      event.preventDefault();
      handlers.redo?.();
      return;
    }
    if (event.key === 'Delete' || event.key === 'Backspace') {
      if (event.key === 'Backspace') event.preventDefault();
      handlers.remove?.();
    }
  }

  onMounted(() => window.addEventListener('keydown', onKeydown));
  onUnmounted(() => window.removeEventListener('keydown', onKeydown));
}
