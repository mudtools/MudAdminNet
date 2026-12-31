import { effectScope } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import { useMediaQuery } from '../use-media-query.js';

type Listener = (event: { matches: boolean }) => void;

function installMatchMedia(initial: boolean) {
  const listeners = new Set<Listener>();
  const addEventListener = vi.fn((_: string, listener: Listener) => {
    listeners.add(listener);
  });
  const removeEventListener = vi.fn((_: string, listener: Listener) => {
    listeners.delete(listener);
  });
  const media = {
    addEventListener,
    matches: initial,
    removeEventListener,
  };
  const original = window.matchMedia;
  window.matchMedia = vi.fn(
    () => media as unknown as MediaQueryList,
  ) as unknown as typeof window.matchMedia;
  return {
    addEventListener,
    emit(matches: boolean) {
      for (const listener of listeners) listener({ matches });
    },
    removeEventListener,
    restore() {
      window.matchMedia = original;
    },
  };
}

let restore: (() => void) | undefined;

afterEach(() => {
  restore?.();
  restore = undefined;
});

describe('响应式媒体查询', () => {
  it('初始化读取当前匹配状态，并在变更事件后更新', () => {
    const media = installMatchMedia(false);
    restore = media.restore;
    const scope = effectScope();
    const matches = scope.run(() => useMediaQuery('(max-width: 768px)'));
    if (!matches) throw new Error('媒体查询未初始化');

    expect(matches.value).toBe(false);
    expect(media.addEventListener).toHaveBeenCalledWith(
      'change',
      expect.any(Function),
    );

    media.emit(true);
    expect(matches.value).toBe(true);
    media.emit(false);
    expect(matches.value).toBe(false);
    scope.stop();
  });

  it('作用域销毁时解绑监听，后续事件不再改写状态', () => {
    const media = installMatchMedia(true);
    restore = media.restore;
    const scope = effectScope();
    const matches = scope.run(() => useMediaQuery('(max-width: 768px)'));
    if (!matches) throw new Error('媒体查询未初始化');

    expect(matches.value).toBe(true);
    scope.stop();

    expect(media.removeEventListener).toHaveBeenCalledWith(
      'change',
      expect.any(Function),
    );
    media.emit(false);
    expect(matches.value).toBe(true);
  });
});
