import { onMounted, onUnmounted } from 'vue';

export interface FlowShortcutHandlers {
  copy?: () => void;
  duplicate?: () => void;
  paste?: () => void;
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

/**
 * 全局快捷键：
 * - Ctrl/Cmd+S 保存（输入态也生效）
 * - Ctrl/Cmd+Z 撤销、Shift+Ctrl/Cmd+Z / Ctrl/Cmd+Y 重做
 * - Ctrl/Cmd+C 复制节点、Ctrl/Cmd+V 粘贴、Ctrl/Cmd+D 快速复制
 * - Delete/Backspace 删除（输入态豁免）
 */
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
    if (modifier && key === 'c') {
      event.preventDefault();
      handlers.copy?.();
      return;
    }
    if (modifier && key === 'v') {
      event.preventDefault();
      handlers.paste?.();
      return;
    }
    if (modifier && key === 'd') {
      event.preventDefault();
      handlers.duplicate?.();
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
