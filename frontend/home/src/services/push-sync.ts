import type { SSEMessage } from '@mud/contracts/sse';
import type { ApplicationRuntime } from '@mud/core';

import { parseCloseReason, parsePushPayload } from '@mud/core/sse';

export interface PushSyncOptions {
  isOnline?: () => boolean;
  onExpire: () => Promise<void> | void;
  onKicked?: (reason?: string) => void;
  onMessage?: (message: SSEMessage) => void;
  runtime: ApplicationRuntime;
}

export function createPushSync(options: PushSyncOptions) {
  let current:
    ReturnType<ApplicationRuntime['sse']['createConnection']> | undefined;
  let disposed = false;

  const stop = () => {
    current?.close();
    current = undefined;
  };

  const canConnect = () =>
    !disposed &&
    options.runtime.sse.enabled &&
    Boolean(options.runtime.session.accessToken) &&
    (options.isOnline?.() ?? true);

  const start = () => {
    stop();
    if (!canConnect()) return;
    current = options.runtime.sse.createConnection({
      onError: () => {
        // 凭证失效由 HTTP 通道或 revoked 控制帧处理，避免重连循环重复清理会话。
      },
      onEvent: (event) => {
        if (event.event === 'revoked') {
          stop();
          void options.onExpire();
          return;
        }
        if (event.event === 'kicked') {
          stop();
          options.onKicked?.(parseCloseReason(event.data));
          return;
        }
        if (event.event !== 'message') return;
        const message = parsePushPayload(event.data);
        if (message) options.onMessage?.(message);
      },
    });
  };

  const handleOffline = () => stop();
  const handleOnline = () => start();
  const handlePageHide = () => stop();
  const handlePageShow = () => {
    // pageshow 在首屏加载与 bfcache 恢复时都会触发；连接仍存活时重建只是无谓重连，
    // 还会放大「欢迎票据被并发建连抢先消费」的窗口。
    if (!current || current.closed) {
      start();
    }
  };

  if (typeof window !== 'undefined') {
    window.addEventListener('offline', handleOffline);
    window.addEventListener('online', handleOnline);
    window.addEventListener('pagehide', handlePageHide);
    window.addEventListener('pageshow', handlePageShow);
  }
  options.runtime.sse.registerStopHandler(stop);

  return {
    destroy() {
      disposed = true;
      if (typeof window !== 'undefined') {
        window.removeEventListener('offline', handleOffline);
        window.removeEventListener('online', handleOnline);
        window.removeEventListener('pagehide', handlePageHide);
        window.removeEventListener('pageshow', handlePageShow);
      }
      options.runtime.sse.registerStopHandler(null);
      stop();
    },
    start,
    stop,
  };
}
