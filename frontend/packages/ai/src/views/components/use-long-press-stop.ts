import type { AiPushStopMode } from '@mud/contracts/ai';

import { onBeforeUnmount } from 'vue';

/**
 * 停止按钮长按手势：短按走 graceful（下一模型步安全边界收口），长按走 immediate（立即断流）。
 * 返回与模板事件同名的处理器；指针路径与键盘路径去重，避免同一手势重复下发停止信号。
 */
export function useLongPressStop(
  onStop: (mode: AiPushStopMode) => void,
  delayMs = 600,
) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  let fired = false;
  let suppressClick = false;

  function clearTimer() {
    if (timer !== undefined) {
      clearTimeout(timer);
      timer = undefined;
    }
  }

  function onStopPointerDown() {
    fired = false;
    clearTimer();
    timer = setTimeout(() => {
      timer = undefined;
      fired = true;
      onStop('immediate');
    }, delayMs);
  }

  function onStopPointerUp() {
    const longPressed = fired;
    clearTimer();
    // 无论是否长按，pointerup 后的 click 都需要抑制
    suppressClick = true;
    if (!longPressed) {
      onStop('graceful');
    }
  }

  function onStopPointerLeave() {
    clearTimer();
  }

  function onStopClick() {
    if (suppressClick) {
      suppressClick = false;
      return;
    }
    // 键盘可达性：Enter/Space 只触发 click（无 pointerdown/up）
    onStop('graceful');
  }

  onBeforeUnmount(clearTimer);

  return {
    onStopClick,
    onStopPointerDown,
    onStopPointerLeave,
    onStopPointerUp,
  };
}
