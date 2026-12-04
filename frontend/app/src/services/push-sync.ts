import type { AppEventBus } from '@/utils/event-bus';
import type { ApplicationRuntime } from '@mud/core';

import { createPushSyncCore } from '@mud/core';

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
  let disposed = false;
  let latestPushToken: string | undefined;
  let pendingPushToken: string | undefined;
  let pushTokenTask: Promise<void> | undefined;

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

  // 连接与 revoked/kicked/message 分发由 @mud/core 统一实现；
  // 端侧只注入 eventBus 语义与「失效时丢弃待上报令牌」。
  const core = createPushSyncCore({
    onExpire: () => {
      latestPushToken = undefined;
      pendingPushToken = undefined;
      options.onExpire();
    },
    onKicked: () => options.onKicked?.(),
    onMessage: (message) => {
      options.eventBus.emit('message:received', message);
      options.eventBus.emit('messages:changed', undefined);
    },
    runtime: options.runtime,
  });

  const removeSession = options.eventBus.on('session:changed', (enabled) => {
    if (enabled) {
      core.start();
      void flushPushToken();
    } else {
      core.stop();
      latestPushToken = undefined;
      pendingPushToken = undefined;
    }
  });
  const removeNetwork = options.eventBus.on('network:change', (online) => {
    if (online) {
      core.start();
      void flushPushToken();
    } else {
      core.stop();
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
      latestPushToken = undefined;
      pendingPushToken = undefined;
      core.destroy();
    },
    getPushToken: () => latestPushToken,
    retryPushToken: flushPushToken,
    start: core.start,
    stop: core.stop,
    waitForPushTokenReport: () => pushTokenTask ?? Promise.resolve(),
  };
}
