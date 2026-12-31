/* eslint-disable vue/one-component-per-file */
import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  useLayoutContentStyle,
  useLayoutHeaderStyle,
} from '../use-layout-style';

class FakeResizeObserver {
  static instances: FakeResizeObserver[] = [];
  callback: ResizeObserverCallback;
  disconnect = vi.fn();
  observe = vi.fn();
  constructor(callback: ResizeObserverCallback) {
    this.callback = callback;
    FakeResizeObserver.instances.push(this);
  }
}

describe('useLayoutContentStyle', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.useRealTimers();
    FakeResizeObserver.instances = [];
  });

  it('挂载时监听尺寸变化，卸载时断开观察并清理窗口监听与定时器', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('ResizeObserver', FakeResizeObserver);
    const removeSpy = vi.spyOn(window, 'removeEventListener');
    let api: ReturnType<typeof useLayoutContentStyle> | undefined;
    const Component = defineComponent({
      setup() {
        api = useLayoutContentStyle();
        return () => h('div', { ref: api?.contentElement });
      },
    });
    const app = createApp(Component);
    app.mount(document.createElement('div'));

    expect(FakeResizeObserver.instances).toHaveLength(1);
    const observer = FakeResizeObserver.instances[0];
    if (!observer) {
      throw new Error('未创建 ResizeObserver');
    }
    expect(observer.observe).toHaveBeenCalledTimes(1);
    expect(api?.visibleDomRect.value).toBeNull();

    // 尺寸变化触发防抖计算后写入可见区域
    observer.callback([], observer as unknown as ResizeObserver);
    vi.advanceTimersByTime(20);
    expect(api?.visibleDomRect.value).not.toBeNull();

    // 窗口尺寸变化同样调度重算
    window.dispatchEvent(new Event('resize'));
    vi.advanceTimersByTime(20);

    app.unmount();
    expect(observer.disconnect).toHaveBeenCalledTimes(1);
    expect(removeSpy).toHaveBeenCalledWith('resize', expect.any(Function));
    removeSpy.mockRestore();
  });

  it('卸载会取消尚未执行的防抖重算', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('ResizeObserver', FakeResizeObserver);
    const app = createApp(
      defineComponent({
        setup() {
          const api = useLayoutContentStyle();
          return () => h('div', { ref: api.contentElement });
        },
      }),
    );
    app.mount(document.createElement('div'));
    const observer = FakeResizeObserver.instances[0];
    if (!observer) {
      throw new Error('未创建 ResizeObserver');
    }
    observer.callback([], observer as unknown as ResizeObserver);
    expect(vi.getTimerCount()).toBeGreaterThan(0);
    app.unmount();
    expect(vi.getTimerCount()).toBe(0);
  });
});

describe('useLayoutHeaderStyle', () => {
  it('读写头部高度 CSS 变量', () => {
    const style = useLayoutHeaderStyle();
    style.setLayoutHeaderHeight(64);
    expect(style.getLayoutHeaderHeight()).toBe(64);
    style.setLayoutHeaderHeight(90);
    expect(style.getLayoutHeaderHeight()).toBe(90);
  });
});
