import type { AppEventBus } from '@/utils/event-bus';
import type { ApplicationRuntime } from '@mud/core';

import { parseCloseReason, parsePushPayload } from '@mud/core';

export interface PushSyncOptions {
  eventBus: AppEventBus;
  isOnline?: () => boolean;
  notify?: (notice: { message: string; type?: 'fail' | 'text' }) => void;
  onExpire: () => void;
  onKicked?: () => void;
  reportPushToken?: (pushToken: string) => Promise<unknown>;
  runtime: ApplicationRuntime;
}

export function createPushSync(options: PushSyncOptions) {
  let current:
    ReturnType<ApplicationRuntime['sse']['createConnection']> | undefined;
  let disposed = false;
  let latestPushToken: string | undefined;
  let pendingPushToken: string | undefined;
  let pushTokenTask: Promise<void> | undefined;

  const close = () => {
    current?.close();
    current = undefined;
  };

  const notifyPushTokenFailure = () => {
    if (disposed) return;
    options.notify?.({
      message: '设备推送令牌上报失败，已保留待重试；站内信仍可使用。',
      type: 'fail',
    });
  };

  async function flushPushToken() {
    if (
      disposed ||
      !pendingPushToken ||
      !options.reportPushToken ||
      !options.runtime.session.accessToken ||
      !(options.isOnline?.() ?? true) ||
      pushTokenTask
    ) {
      return;
    }
    const token = pendingPushToken;
    pushTokenTask = (async () => {
      try {
        await options.reportPushToken?.(token);
        if (pendingPushToken === token) pendingPushToken = undefined;
      } catch {
        // 令牌只保留在内存中；错误提示和日志均不得回显令牌。
        notifyPushTokenFailure();
      }
    })();
    try {
      await pushTokenTask;
    } finally {
      pushTokenTask = undefined;
    }
  }

  const start = () => {
    close();
    if (
      disposed ||
      !options.runtime.sse.enabled ||
      !options.runtime.session.accessToken
    ) {
      return;
    }
    current = options.runtime.sse.createConnection({
      onEvent: (event) => {
        if (event.event === 'revoked') {
          close();
          latestPushToken = undefined;
          pendingPushToken = undefined;
          options.onExpire();
          return;
        }
        if (event.event === 'kicked') {
          close();
          options.onKicked?.();
          return;
        }
        const message = parsePushPayload(event.data);
        if (!message) return;
        options.eventBus.emit('message:received', message);
        options.eventBus.emit('messages:changed', undefined);
      },
      onError: () => {
        // 401/403 由 HTTP 通道或下次业务请求兜底；不在 SSE 重连循环里反复弹窗。
      },
    });
  };

  options.runtime.sse.registerStopHandler(close);
  const removeSession = options.eventBus.on('session:changed', (enabled) => {
    if (enabled) {
      start();
      void flushPushToken();
    } else {
      close();
      latestPushToken = undefined;
      pendingPushToken = undefined;
    }
  });
  const removeNetwork = options.eventBus.on('network:change', (online) => {
    if (online) {
      start();
      void flushPushToken();
    } else {
      close();
    }
  });
  const removePushToken = options.eventBus.on('push:token', (token) => {
    const value = token.trim();
    if (!value || !options.reportPushToken) return;
    latestPushToken = value;
    pendingPushToken = value;
    void flushPushToken();
  });

  return {
    destroy() {
      disposed = true;
      removeSession();
      removeNetwork();
      removePushToken();
      options.runtime.sse.registerStopHandler(null);
      latestPushToken = undefined;
      pendingPushToken = undefined;
      close();
    },
    getPushToken: () => latestPushToken,
    retryPushToken: flushPushToken,
    start,
    stop: close,
    waitForPushTokenReport: () => pushTokenTask ?? Promise.resolve(),
  };
}

export function closeReason(eventData?: null | string) {
  return parseCloseReason(eventData);
}
