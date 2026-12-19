import type { AppEventBus } from '@/utils/event-bus';
import type { PluginListenerHandle } from '@capacitor/core';
import type { SSEMessage } from '@mud/contracts';

import { $t as t } from '@/locales';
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

/** 注销原生推送时等待在途注册任务的硬上限：登出不能被推送流程无限期卡住。 */
const DESTROY_TIMEOUT = 3000;

const MESSAGE_SOURCES = new Set<SSEMessage['source']>([
  'backend',
  'llm',
  'notice',
  'workflow',
]);

/**
 * 推送负载里的跳转字段在不同通道写法不一（APNs / FCM / 后端消息落库）。
 * 全部兼容，缺失时返回 undefined，由调用方提示「当前端不可打开」。
 */
function readLink(data: Record<string, unknown> | undefined) {
  if (!data) return undefined;
  for (const key of ['link', 'path', 'url', 'route']) {
    const value = data[key];
    if (typeof value === 'string' && value.trim()) return value.trim();
  }
  return undefined;
}

/**
 * 把原生推送通知归一化成与 SSE 同构的 `SSEMessage`。
 *
 * 首页与角标只认 `message:received` / `messages:changed` 两个事件，原生推送必须与 SSE
 * 走同一条事件口径，否则用户收到系统通知后应用内数字不会刷新。
 */
function toSseMessage(notification: {
  body?: string;
  data?: unknown;
  id?: string;
  title?: string;
}): SSEMessage {
  const raw = notification.data;
  const data: Record<string, unknown> =
    raw && typeof raw === 'object' ? (raw as Record<string, unknown>) : {};
  const source = MESSAGE_SOURCES.has(data.source as SSEMessage['source'])
    ? (data.source as SSEMessage['source'])
    : 'notice';
  const link = readLink(data);
  const title = notification.title ?? data.title;
  return {
    data,
    message: notification.body ?? String(data.message ?? ''),
    messageId: String(data.messageId ?? notification.id ?? Date.now()),
    source,
    timestamp: Date.now(),
    type: 'message',
    ...(link ? { path: link } : {}),
    ...(title ? { title: String(title) } : {}),
  };
}

function withTimeout(task: Promise<unknown>, timeout: number) {
  return Promise.race([
    task,
    new Promise((resolve) => {
      setTimeout(resolve, timeout);
    }),
  ]);
}

export async function registerNativePush(
  options: NativePushOptions,
): Promise<NativePushController> {
  const unavailableMessage = t('pages.app.runtime.push.unavailable');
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
        await PushNotifications.addListener(
          'pushNotificationReceived',
          (event) => {
            options.eventBus.emit(
              'message:received',
              toSseMessage(event.notification),
            );
            options.eventBus.emit('messages:changed', undefined);
            // 收到推送不等于「回到前台」：页面把 app:resume 当作重载信号，
            // 每条通知都发会让正在阅读的列表被整表重置。
          },
        ),
      );
      installedListeners.add('pushNotificationReceived');
    }
    if (!installedListeners.has('pushNotificationActionPerformed')) {
      listeners.push(
        await PushNotifications.addListener(
          'pushNotificationActionPerformed',
          (event) => {
            options.eventBus.emit(
              'push:action',
              readLink(event.notification.data),
            );
            options.eventBus.emit(
              'message:received',
              toSseMessage(event.notification),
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
            message: t('pages.app.runtime.push.permissionDenied'),
            type: 'text',
          });
          return;
        }
        registerAttempted = true;
        await PushNotifications.register();
      } catch {
        options.notify({
          message: t('pages.app.runtime.push.registerFailed'),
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
      // 在途注册任务可能因系统权限弹窗一直挂起；登出链路必须能自己走完。
      if (registrationTask)
        await withTimeout(registrationTask, DESTROY_TIMEOUT);
      const results = await Promise.allSettled([
        ...(registerAttempted ? [PushNotifications.unregister()] : []),
        ...listeners.map((handle) => handle.remove()),
      ]);
      if (results.some((result) => result.status === 'rejected')) {
        options.notify({
          message: t('pages.app.runtime.push.unregisterIncomplete'),
          type: 'fail',
        });
      }
    },
    retry,
  };
}
