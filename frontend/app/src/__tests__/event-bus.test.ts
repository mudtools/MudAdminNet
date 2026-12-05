import { createAppEventBus } from '@/utils/event-bus';
import { afterEach, describe, expect, it, vi } from 'vitest';

afterEach(() => {
  vi.restoreAllMocks();
});

describe('APP 事件总线', () => {
  it('单个监听器抛错不中断其余监听器', () => {
    const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});
    const bus = createAppEventBus();
    const second = vi.fn();

    bus.on('network:change', () => {
      throw new Error('监听器异常');
    });
    bus.on('network:change', second);

    expect(() => bus.emit('network:change', false)).not.toThrow();
    expect(second).toHaveBeenCalledWith(false);
    expect(errorSpy).toHaveBeenCalled();
  });

  it('回调内 off 自身不影响本轮其余监听器', () => {
    const bus = createAppEventBus();
    const second = vi.fn();
    const first = vi.fn(() => {
      bus.off('network:change', first);
    });

    bus.on('network:change', first);
    bus.on('network:change', second);

    bus.emit('network:change', true);

    expect(first).toHaveBeenCalledTimes(1);
    expect(second).toHaveBeenCalledTimes(1);

    bus.emit('network:change', true);

    expect(first).toHaveBeenCalledTimes(1);
    expect(second).toHaveBeenCalledTimes(2);
  });

  it('on 返回的取消函数与 off 等价', () => {
    const bus = createAppEventBus();
    const listener = vi.fn();
    const dispose = bus.on('session:changed', listener);

    bus.emit('session:changed', true);
    dispose();
    bus.emit('session:changed', false);

    expect(listener).toHaveBeenCalledTimes(1);
    expect(listener).toHaveBeenCalledWith(true);
  });
});
