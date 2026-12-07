/**
 * 渲染节流器：把流式增量合并到下一帧，并限制最小重解析间隔。
 *
 * PC 与 APP 的 Markdown 组件共用同一份节流实现，避免两套 `rAF + setTimeout`
 * 逻辑各自演化；组件只负责 `paint()` 与 `decorate()`。
 */
export interface PaintScheduler {
  /** 取消尚未执行的合并帧与定时器 */
  cancel(): void;
  /** 立即执行一次 paint（结束帧使用） */
  flush(): void;
  /** 合并到下一帧，并保证两次 paint 至少间隔 intervalMs */
  schedule(): void;
}

export function createPaintScheduler(
  paint: () => void,
  intervalMs = 80,
): PaintScheduler {
  let frame: null | number = null;
  let timer: null | ReturnType<typeof setTimeout> = null;
  let lastRunAt = 0;
  let cancelled = false;

  function run() {
    lastRunAt = Date.now();
    paint();
  }

  function clearTimer() {
    if (timer !== null) {
      clearTimeout(timer);
      timer = null;
    }
  }

  function cancel() {
    cancelled = true;
    if (frame !== null) {
      cancelAnimationFrame(frame);
      frame = null;
    }
    clearTimer();
  }

  function flush() {
    if (cancelled) {
      return;
    }
    if (frame !== null) {
      cancelAnimationFrame(frame);
      frame = null;
    }
    clearTimer();
    run();
  }

  function schedule() {
    if (cancelled || frame !== null) {
      return;
    }
    frame = requestAnimationFrame(() => {
      frame = null;
      if (cancelled) {
        return;
      }
      const gap = intervalMs - (Date.now() - lastRunAt);
      if (gap <= 0) {
        run();
        return;
      }
      clearTimer();
      timer = setTimeout(() => {
        timer = null;
        if (cancelled) {
          return;
        }
        run();
      }, gap);
    });
  }

  return { cancel, flush, schedule };
}
