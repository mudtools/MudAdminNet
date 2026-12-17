import type { SSEMessage } from '@mud/contracts/sse';
import type { ApplicationRuntime } from '@mud/core';

import { createPushSyncCore } from '@mud/core';

export interface PushSyncOptions {
  isOnline?: () => boolean;
  onExpire: () => Promise<void> | void;
  onDictChanged?: (types: string[], version?: number) => void;
  onKicked?: (reason?: string) => void;
  onMessage?: (message: SSEMessage) => void;
  runtime: ApplicationRuntime;
}

/**
 * 业务端 SSE 生命周期：连接与 revoked/kicked/message/dict-changed 分发由 `@mud/core` 统一实现，
 * 这里只保留端侧差异——网络/页面可见性监听与联网判断。
 */
export function createPushSync(options: PushSyncOptions) {
  const core = createPushSyncCore({
    isOnline: options.isOnline,
    onDictChanged: options.onDictChanged,
    onExpire: options.onExpire,
    onKicked: options.onKicked,
    onMessage: options.onMessage,
    runtime: options.runtime,
  });

  const handleOffline = () => core.stop();
  const handleOnline = () => core.start();
  const handlePageHide = () => core.stop();
  const handlePageShow = () => {
    // pageshow 在首屏加载与 bfcache 恢复时都会触发；连接仍存活时重建只是无谓重连，
    // 还会放大「欢迎票据被并发建连抢先消费」的窗口。
    if (!core.connected()) {
      core.start();
    }
  };

  if (typeof window !== 'undefined') {
    window.addEventListener('offline', handleOffline);
    window.addEventListener('online', handleOnline);
    window.addEventListener('pagehide', handlePageHide);
    window.addEventListener('pageshow', handlePageShow);
  }

  return {
    destroy() {
      if (typeof window !== 'undefined') {
        window.removeEventListener('offline', handleOffline);
        window.removeEventListener('online', handleOnline);
        window.removeEventListener('pagehide', handlePageHide);
        window.removeEventListener('pageshow', handlePageShow);
      }
      core.destroy();
    },
    start: core.start,
    stop: core.stop,
  };
}
