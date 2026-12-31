import type { NetworkMonitor } from '@/composables/network';

import { createApp, nextTick } from 'vue';

import NetworkBanner from '@/components/NetworkBanner.vue';
import { createNetworkMonitor } from '@/composables/network';
import { eventBusKey, networkKey } from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import { afterEach, describe, expect, it, vi } from 'vitest';

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Icon: defineComponent({ render: () => h('span') }),
  };
});

const mounted: ReturnType<typeof createApp>[] = [];

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('网络状态监控', () => {
  it('重复 start 只挂载一次监听，stop 后解绑', async () => {
    const bus = createAppEventBus();
    const listener = vi.fn();
    bus.on('network:change', listener);
    const monitor = createNetworkMonitor({
      eventBus: bus,
      getOnline: () => true,
    });

    await monitor.start();
    await monitor.start();
    window.dispatchEvent(new Event('offline'));

    expect(monitor.online).toBe(false);
    expect(listener).toHaveBeenCalledTimes(1);
    expect(listener).toHaveBeenCalledWith(false);

    window.dispatchEvent(new Event('online'));
    expect(listener).toHaveBeenCalledTimes(2);
    expect(listener).toHaveBeenLastCalledWith(true);

    await monitor.stop();
    window.dispatchEvent(new Event('offline'));
    expect(monitor.online).toBe(true);
    expect(listener).toHaveBeenCalledTimes(2);
  });

  it('原生插件不可用时降级到 window 事件', async () => {
    const bus = createAppEventBus();
    const listener = vi.fn();
    bus.on('network:change', listener);
    const native = {
      addListener: vi.fn(),
      getStatus: vi.fn().mockRejectedValue(new Error('原生插件不可用')),
    };
    const monitor = createNetworkMonitor({
      eventBus: bus,
      getOnline: () => true,
      native,
      source: 'native',
    });

    await monitor.start();
    window.dispatchEvent(new Event('offline'));

    expect(monitor.online).toBe(false);
    expect(listener).toHaveBeenCalledWith(false);

    await monitor.stop();
    window.dispatchEvent(new Event('online'));
    expect(monitor.online).toBe(false);
  });

  it('原生状态变化触发事件，启动状态差异也会通知订阅方', async () => {
    const bus = createAppEventBus();
    const listener = vi.fn();
    bus.on('network:change', listener);
    let notify: ((status: { connected: boolean }) => void) | undefined;
    const remove = vi.fn();
    const native = {
      addListener: vi.fn(
        async (callback: (status: { connected: boolean }) => void) => {
          notify = callback;
          return remove;
        },
      ),
      getStatus: vi.fn().mockResolvedValue({ connected: false }),
    };
    const monitor = createNetworkMonitor({
      eventBus: bus,
      getOnline: () => true,
      native,
      source: 'native',
    });

    await monitor.start();
    expect(monitor.online).toBe(false);
    expect(listener).toHaveBeenCalledWith(false);

    notify?.({ connected: true });
    expect(monitor.online).toBe(true);
    expect(listener).toHaveBeenLastCalledWith(true);

    await monitor.stop();
    expect(remove).toHaveBeenCalledTimes(1);
  });
});

describe('离线提示条', () => {
  function mountBanner(initialOnline: boolean) {
    const bus = createAppEventBus();
    const online = initialOnline;
    const network = {
      get online() {
        return online;
      },
      source: 'h5',
      start: async () => undefined,
      stop: async () => undefined,
    } satisfies NetworkMonitor;
    const root = document.createElement('div');
    document.body.append(root);
    const app = createApp(NetworkBanner);
    app.provide(eventBusKey, bus);
    app.provide(networkKey, network);
    app.mount(root);
    mounted.push(app);
    return { bus, root };
  }

  it('随 network:change 事件响应离线与恢复', async () => {
    const { bus, root } = mountBanner(false);
    await nextTick();
    expect(root.querySelector('.network-banner')).not.toBeNull();

    bus.emit('network:change', true);
    await nextTick();
    expect(root.querySelector('.network-banner')).toBeNull();

    bus.emit('network:change', false);
    await nextTick();
    expect(root.querySelector('.network-banner')).not.toBeNull();
  });

  it('在线启动时不渲染提示条，事件到达后出现', async () => {
    const { bus, root } = mountBanner(true);
    await nextTick();
    expect(root.querySelector('.network-banner')).toBeNull();

    bus.emit('network:change', false);
    await nextTick();
    expect(root.querySelector('.network-banner')).not.toBeNull();
  });

  it('卸载后不再响应网络事件', async () => {
    const { bus, root } = mountBanner(true);
    await nextTick();
    const app = mounted.pop();
    app?.unmount();

    expect(() => bus.emit('network:change', false)).not.toThrow();
    expect(root.querySelector('.network-banner')).toBeNull();
  });
});
