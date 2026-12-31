import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { createPaintScheduler } from '../core/scheduler.js';

let nextFrameId = 1;
const frames = new Map<number, ReturnType<typeof setTimeout>>();

beforeEach(() => {
  vi.useFakeTimers();
  nextFrameId = 1;
  frames.clear();
  vi.stubGlobal('requestAnimationFrame', (callback: FrameRequestCallback) => {
    const id = nextFrameId;
    nextFrameId += 1;
    const timer = setTimeout(() => {
      frames.delete(id);
      callback(Date.now());
    }, 16);
    frames.set(id, timer);
    return id;
  });
  vi.stubGlobal('cancelAnimationFrame', (id: number) => {
    const timer = frames.get(id);
    if (timer) {
      clearTimeout(timer);
      frames.delete(id);
    }
  });
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('createPaintScheduler', () => {
  it('连续 schedule 合并为一次，并限制最小重绘间隔', () => {
    const paint = vi.fn();
    const scheduler = createPaintScheduler(paint, 80);

    scheduler.schedule();
    scheduler.schedule();
    scheduler.schedule();
    expect(paint).not.toHaveBeenCalled();

    // 首次调度没有历史绘制时间，下一帧立即执行
    vi.advanceTimersByTime(16);
    expect(paint).toHaveBeenCalledTimes(1);

    // 距上次绘制不足 80ms 时继续合并延迟到间隔满足
    scheduler.schedule();
    vi.advanceTimersByTime(15);
    expect(paint).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(1);
    expect(paint).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(64);
    expect(paint).toHaveBeenCalledTimes(2);
  });

  it('flush 立即执行并取消已排队的帧与定时器', () => {
    const paint = vi.fn();
    const scheduler = createPaintScheduler(paint, 80);

    scheduler.schedule();
    scheduler.flush();
    expect(paint).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(500);
    expect(paint).toHaveBeenCalledTimes(1);
  });

  it('cancel 后 schedule/flush 都不再执行', () => {
    const paint = vi.fn();
    const scheduler = createPaintScheduler(paint, 80);

    scheduler.schedule();
    scheduler.cancel();
    vi.advanceTimersByTime(500);
    expect(paint).not.toHaveBeenCalled();

    scheduler.schedule();
    scheduler.flush();
    vi.advanceTimersByTime(500);
    expect(paint).not.toHaveBeenCalled();
  });

  it('intervalMs 为 0 时下一帧立即执行', () => {
    const paint = vi.fn();
    const scheduler = createPaintScheduler(paint, 0);

    scheduler.schedule();
    vi.advanceTimersByTime(16);
    expect(paint).toHaveBeenCalledTimes(1);
  });
});
