import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import { useLongPressStop } from './use-long-press-stop';

function setup(delayMs?: number) {
  const onStop = vi.fn();
  const Host = defineComponent({
    setup() {
      const handlers = useLongPressStop(onStop, delayMs);
      return () =>
        h('button', {
          onClick: handlers.onStopClick,
          onPointerdown: handlers.onStopPointerDown,
          onPointerleave: handlers.onStopPointerLeave,
          onPointerup: handlers.onStopPointerUp,
        });
    },
  });
  return { onStop, wrapper: mount(Host) };
}

describe('useLongPressStop', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it('短按走 graceful，随后的 click 被抑制不重复下发', async () => {
    vi.useFakeTimers();
    const { onStop, wrapper } = setup();

    await wrapper.find('button').trigger('pointerdown');
    vi.advanceTimersByTime(300);
    await wrapper.find('button').trigger('pointerup');
    expect(onStop).toHaveBeenCalledTimes(1);
    expect(onStop).toHaveBeenCalledWith('graceful');

    await wrapper.find('button').trigger('click');
    expect(onStop).toHaveBeenCalledTimes(1);
  });

  it('长按达到阈值只发一次 immediate，抬起不发 graceful', async () => {
    vi.useFakeTimers();
    const { onStop, wrapper } = setup();

    await wrapper.find('button').trigger('pointerdown');
    vi.advanceTimersByTime(600);
    expect(onStop).toHaveBeenCalledWith('immediate');

    await wrapper.find('button').trigger('pointerup');
    await wrapper.find('button').trigger('click');
    expect(onStop).toHaveBeenCalledTimes(1);
  });

  it('指针移出取消长按计时器，动作用户松手前不触发停止', async () => {
    vi.useFakeTimers();
    const { onStop, wrapper } = setup();

    await wrapper.find('button').trigger('pointerdown');
    await wrapper.find('button').trigger('pointerleave');
    vi.advanceTimersByTime(1000);
    expect(onStop).not.toHaveBeenCalled();
  });

  it('纯键盘 click 路径走 graceful 且每次都可重复触发', async () => {
    const { onStop, wrapper } = setup();

    await wrapper.find('button').trigger('click');
    await wrapper.find('button').trigger('click');
    expect(onStop).toHaveBeenCalledTimes(2);
    expect(onStop).toHaveBeenNthCalledWith(1, 'graceful');
    expect(onStop).toHaveBeenNthCalledWith(2, 'graceful');
  });

  it('组件卸载清理未到期的长按计时器', async () => {
    vi.useFakeTimers();
    const { onStop, wrapper } = setup();

    await wrapper.find('button').trigger('pointerdown');
    wrapper.unmount();
    vi.advanceTimersByTime(1000);
    expect(onStop).not.toHaveBeenCalled();
  });

  it('阈值可配置：延迟毫秒数内为短按，超过为长按', async () => {
    vi.useFakeTimers();
    const { onStop, wrapper } = setup(200);

    await wrapper.find('button').trigger('pointerdown');
    vi.advanceTimersByTime(200);
    expect(onStop).toHaveBeenCalledWith('immediate');
  });
});
