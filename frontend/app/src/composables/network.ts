import type { AppEventBus } from '@/utils/event-bus';

export interface NetworkMonitor {
  readonly online: boolean;
  readonly source: 'h5' | 'native';
  refresh: () => boolean;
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
  let windowRemove: (() => void) | undefined;

  const update = (next: boolean) => {
    if (online === next) return false;
    online = next;
    options.eventBus?.emit('network:change', next);
    return true;
  };

  return {
    get online() {
      return online;
    },
    get source() {
      return source;
    },
    refresh() {
      return update(getOnline());
    },
    async start() {
      if (source === 'native' && options.native) {
        try {
          online = (await options.native.getStatus()).connected;
          nativeRemove = await options.native.addListener((status) => {
            update(status.connected);
          });
        } catch {
          online = getOnline();
        }
        return;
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
    },
    async stop() {
      windowRemove?.();
      windowRemove = undefined;
      await nativeRemove?.();
      nativeRemove = undefined;
    },
  };
}
