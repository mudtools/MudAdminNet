import type { SSEMessage } from '@/api/common';

import type { SseConnection } from './connection';

import { watch } from 'vue';

import { useAppConfig } from '@/hooks';
import { useAccessStore } from '@/stores';

import { createSseConnection } from './connection';
import { parsePushPayload } from './parse';
import { buildSseUrl } from './url';

export interface NotifySseHandlers {
  /** 业务消息（已完成 JSON 校验与类型收窄） */
  onMessage: (payload: SSEMessage) => void;
  /** 同标识重连或连接数超限：被服务端踢下线 */
  onKicked: () => void;
  /** 会话撤销（强踢/登出/停用/改密/令牌过期） */
  onRevoked: () => void;
  /** 断线重连成功（用于补拉断线期间的消息） */
  onReconnected: () => void;
}

/** 生成本标签页的连接标识：同一页面生命周期内恒定，重连复用 → 服务端幂等替换 */
export function createConnectionId(): string {
  const cryptoObj = globalThis.crypto;
  if (cryptoObj && typeof cryptoObj.randomUUID === 'function') {
    return cryptoObj.randomUUID();
  }
  return `c-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
}

/**
 * 通知中心的 SSE 组合式：负责令牌联动与事件分派，不做业务状态管理。
 *
 * - 令牌变化（登录/刷新/登出）→ 关闭旧连接并用新令牌重建（D6）；
 * - 控制帧按事件名分派，不再把 `kicked` 当业务 JSON 解析（D3）；
 * - 连接标识每标签页恒定，多标签并存互不踢线（D8）。
 */
export function useNotifySse(handlers: NotifySseHandlers): { close: () => void } {
  const { apiURL, clientId, sseEnable } = useAppConfig(
    import.meta.env,
    import.meta.env.PROD,
  );
  const accessStore = useAccessStore();
  const connectionId = createConnectionId();

  let connection: null | SseConnection = null;
  let connectedOnce = false;

  const stop = () => {
    connection?.close();
    connection = null;
  };

  const start = (token?: null | string) => {
    stop();
    if (!sseEnable || !token) {
      return;
    }

    connectedOnce = false;
    connection = createSseConnection({
      headers: { Authorization: `Bearer ${token}` },
      url: buildSseUrl({ apiURL, clientId, connectionId }),
      onError(error) {
        console.warn('[通知] SSE 连接异常，将自动重连', error);
      },
      onEvent(event) {
        if (event.event === 'kicked') {
          handlers.onKicked();
          return;
        }
        if (event.event === 'revoked') {
          handlers.onRevoked();
          return;
        }
        if (event.event !== 'message') {
          return;
        }

        const payload = parsePushPayload(event.data);
        if (payload) {
          handlers.onMessage(payload);
        }
      },
      onOpen() {
        if (connectedOnce) {
          handlers.onReconnected();
        }
        connectedOnce = true;
      },
    });
  };

  const stopWatch = watch(
    () => accessStore.accessToken,
    (token) => start(token),
    { immediate: true },
  );

  return {
    close() {
      stopWatch();
      stop();
    },
  };
}
