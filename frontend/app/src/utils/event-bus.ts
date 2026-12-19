import type { AppEventListener, AppEventName, AppEvents } from '@/types/events';

export function createAppEventBus() {
  const listeners = new Map<AppEventName, Set<AppEventListener<never>>>();

  return {
    emit<TName extends AppEventName>(name: TName, payload: AppEvents[TName]) {
      // 先复制快照：监听器可能在回调里 off 自己或他人，直接遍历 Set 会漏发或重复发。
      for (const listener of [...(listeners.get(name) ?? [])]) {
        try {
          (listener as AppEventListener<TName>)(payload);
        } catch (error) {
          // 单个监听器抛错不得中断其余监听器，否则一次页面级异常会连带静默掉角标、
          // 推送重试等关键链路；这里只记录，不把异常继续抛给 emit 调用方。
          // i18n-ignore 诊断日志，不进入界面
          console.error(`[事件总线] ${String(name)} 监听器执行失败`, error);
        }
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
