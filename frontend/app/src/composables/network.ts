import type { AppEventBus } from '@/utils/event-bus';

export interface NetworkMonitor {
  readonly online: boolean;
  readonly source: 'h5' | 'native';
  start: () => Promise<void>;
  stop: () => Promise<void>;
}

export interface NativeNetworkAdapter {
  getStatus: () => Promise<{ connected: boolean }>;
  addListener: (
    listener: (status: { connected: boolean }) => void,
  ) => Promise<() => Promise<void> | void>;
}

export interface NetworkMonitorOptions {
  eventBus?: AppEventBus;
  getOnline?: () => boolean;
  native?: NativeNetworkAdapter;
  source?: 'h5' | 'native';
}

export function createNetworkMonitor(
  options: NetworkMonitorOptions = {},
): NetworkMonitor {
  const getOnline = options.getOnline ?? (() => navigator.onLine);
  const source = options.source ?? 'h5';
  let online = getOnline();
  let nativeRemove: (() => Promise<void> | void) | undefined;
  let startTask: Promise<void> | undefined;
  let windowRemove: (() => void) | undefined;

  const update = (next: boolean) => {
    if (online === next) return false;
    online = next;
    options.eventBus?.emit('network:change', next);
    return true;
  };

  async function attach(): Promise<void> {
    if (source === 'native' && options.native) {
      try {
        // 原生状态变化与 window 事件同口径走 update()，否则启动期状态变化不会通知订阅方
        update((await options.native.getStatus()).connected);
        nativeRemove = await options.native.addListener((status) => {
          update(status.connected);
        });
        return;
      } catch {
        // 原生插件不可用时必须降级到 window 事件，否则整端永久失去网络感知。
        update(getOnline());
      }
    }
    if (typeof window === 'undefined') return;
    const onOnline = () => update(true);
    const onOffline = () => update(false);
    window.addEventListener('online', onOnline);
    window.addEventListener('offline', onOffline);
    windowRemove = () => {
      window.removeEventListener('online', onOnline);
      window.removeEventListener('offline', onOffline);
    };
  }

  return {
    get online() {
      return online;
    },
    get source() {
      return source;
    },
    // 重复 start 必须复用同一次挂载，避免叠加监听器并在 stop 时只解绑最后一组
    start() {
      startTask ??= attach();
      return startTask;
    },
    async stop() {
      startTask = undefined;
      windowRemove?.();
      windowRemove = undefined;
      await nativeRemove?.();
      nativeRemove = undefined;
    },
  };
}
