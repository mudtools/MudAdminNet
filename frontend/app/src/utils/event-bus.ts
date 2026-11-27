import type { AppEventListener, AppEventName, AppEvents } from '@/types/events';

export function createAppEventBus() {
  const listeners = new Map<AppEventName, Set<AppEventListener<never>>>();

  return {
    emit<TName extends AppEventName>(name: TName, payload: AppEvents[TName]) {
      for (const listener of listeners.get(name) ?? []) {
        (listener as AppEventListener<TName>)(payload);
      }
    },
    off<TName extends AppEventName>(
      name: TName,
      listener: AppEventListener<TName>,
    ) {
      listeners.get(name)?.delete(listener as AppEventListener<never>);
    },
    on<TName extends AppEventName>(
      name: TName,
      listener: AppEventListener<TName>,
    ) {
      let eventListeners = listeners.get(name);
      if (!eventListeners) {
        eventListeners = new Set();
        listeners.set(name, eventListeners);
      }
      eventListeners.add(listener as AppEventListener<never>);
      return () => this.off(name, listener);
    },
  };
}

export type AppEventBus = ReturnType<typeof createAppEventBus>;
