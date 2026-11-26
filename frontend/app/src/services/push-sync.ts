import type { AppEventBus } from '@/utils/event-bus';
import type { ApplicationRuntime } from '@mud/core';

import { parseCloseReason, parsePushPayload } from '@mud/core';

export interface PushSyncOptions {
  eventBus: AppEventBus;
  onExpire: () => void;
  runtime: ApplicationRuntime;
}

export function createPushSync(options: PushSyncOptions) {
  let current:
    ReturnType<ApplicationRuntime['sse']['createConnection']> | undefined;
  let disposed = false;

  const close = () => {
    current?.close();
    current = undefined;
  };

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
          options.onExpire();
          return;
        }
        if (event.event === 'kicked') {
          close();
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
    if (enabled) start();
    else close();
  });
  const removeNetwork = options.eventBus.on('network:change', (online) => {
    if (online) start();
    else close();
  });

  return {
    destroy() {
      disposed = true;
      removeSession();
      removeNetwork();
      options.runtime.sse.registerStopHandler(null);
      close();
    },
    start,
    stop: close,
  };
}

export function closeReason(eventData?: null | string) {
  return parseCloseReason(eventData);
}
