import type { AppEventBus } from '@/utils/event-bus';
import type { PluginListenerHandle } from '@capacitor/core';

import { Capacitor } from '@capacitor/core';
import { PushNotifications } from '@capacitor/push-notifications';

export interface NativePushNotice {
  message: string;
  type?: 'fail' | 'text';
}

export interface NativePushOptions {
  eventBus: AppEventBus;
  notify: (notice: NativePushNotice) => void;
}

export interface NativePushController {
  destroy: () => Promise<void>;
  retry: () => Promise<void>;
}

export async function registerNativePush(
  options: NativePushOptions,
): Promise<NativePushController> {
  const unavailableMessage = '当前环境不支持原生推送，将仅使用站内信。';
  if (
    !Capacitor.isNativePlatform() ||
    !Capacitor.isPluginAvailable('PushNotifications')
  ) {
    options.notify({ message: unavailableMessage, type: 'text' });
    return {
      destroy: async () => undefined,
      async retry() {
        options.notify({ message: unavailableMessage, type: 'text' });
      },
    };
  }

  const listeners: PluginListenerHandle[] = [];
  const installedListeners = new Set<string>();
  let listenersReady = false;
  let registrationTask: Promise<void> | undefined;
  let registerAttempted = false;
  let destroyed = false;

  async function installListeners() {
    if (listenersReady || destroyed) return;
    if (!installedListeners.has('registration')) {
      listeners.push(
        await PushNotifications.addListener('registration', (token) => {
          const value = token.value.trim();
          if (!destroyed && value) options.eventBus.emit('push:token', value);
        }),
      );
      installedListeners.add('registration');
    }
    if (!installedListeners.has('pushNotificationReceived')) {
      listeners.push(
        await PushNotifications.addListener('pushNotificationReceived', () => {
          options.eventBus.emit('messages:changed', undefined);
          options.eventBus.emit('app:resume', undefined);
        }),
      );
      installedListeners.add('pushNotificationReceived');
    }
    if (!installedListeners.has('pushNotificationActionPerformed')) {
      listeners.push(
        await PushNotifications.addListener(
          'pushNotificationActionPerformed',
          (event) => {
            const data = event.notification.data;
            const link = data?.link ?? data?.path;
            options.eventBus.emit(
              'push:action',
              typeof link === 'string' ? link : undefined,
            );
            options.eventBus.emit('messages:changed', undefined);
          },
        ),
      );
      installedListeners.add('pushNotificationActionPerformed');
    }
    listenersReady = true;
  }

  async function retry() {
    if (destroyed) return;
    if (registrationTask) return registrationTask;
    registrationTask = (async () => {
      try {
        await installListeners();
        if (destroyed) return;
        let status = await PushNotifications.checkPermissions();
        if (status.receive !== 'granted') {
          status = await PushNotifications.requestPermissions();
        }
        if (destroyed) return;
        if (status.receive !== 'granted') {
          options.notify({
            message: '通知权限未开启，移动端将仅使用站内信。',
            type: 'text',
          });
          return;
        }
        registerAttempted = true;
        await PushNotifications.register();
      } catch {
        options.notify({
          message: '原生推送注册失败，请在“我的”页面重试；站内信仍可使用。',
          type: 'fail',
        });
      }
    })();
    try {
      await registrationTask;
    } finally {
      registrationTask = undefined;
    }
  }

  void retry();

  return {
    async destroy() {
      if (destroyed) return;
      destroyed = true;
      await registrationTask;
      const results = await Promise.allSettled([
        ...(registerAttempted ? [PushNotifications.unregister()] : []),
        ...listeners.map((handle) => handle.remove()),
      ]);
      if (results.some((result) => result.status === 'rejected')) {
        options.notify({
          message: '原生推送注销未完成，请重新打开应用后检查通知权限。',
          type: 'fail',
        });
      }
    },
    retry,
  };
}
