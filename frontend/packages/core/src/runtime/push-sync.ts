import type { SSEMessage } from '@mud/contracts/sse';

import type { SseConnection } from '../sse/index.js';
import type { ApplicationRuntime } from './runtime.js';
import type { RuntimeSseConnectionOptions } from './sse.js';

import {
  parseCloseReason,
  parseDictChangedMessage,
  parsePushPayload,
  toDictVersionNumber,
} from '../sse/index.js';

export interface PushSyncCoreOptions {
  /** 是否允许建连（网络恢复判断由端侧注入） */
  isOnline?: () => boolean;
  /** 收到 `revoked` 控制帧：本端会话已失效，由端侧执行清理 */
  onExpire: () => Promise<void> | void;
  /** 收到 `kicked` 控制帧：本端连接被其他设备替换 */
  onKicked?: (reason?: string) => void;
  /** 收到业务消息（已按协议口径校验负载，非 JSON 直接丢弃） */
  onMessage?: (message: SSEMessage) => void;
  /** 收到字典变更帧（types 为空数组表示全量刷新；version 解析失败为 undefined） */
  onDictChanged?: (types: string[], version?: number) => void;
  runtime: Pick<ApplicationRuntime, 'session' | 'sse'>;
}

export interface PushSyncCore {
  /** 当前连接是否存活（端侧据此避免重复建连） */
  connected: () => boolean;
  /** 注销运行时停听钩子并断开连接，端侧监听由各自销毁流程处理 */
  destroy: () => void;
  start: () => void;
  stop: () => void;
}

/**
 * push-sync 的连接与事件分发的唯一实现。
 *
 * 三端差异（是否上报 pushToken、是否走 eventBus、是否提示 toast、是否处理网络恢复）
 * 全部由端侧包装层注入，这里只保留「建连 → 分发 revoked / kicked / message / dict-changed」这条同构链路。
 */
export function createPushSyncCore(options: PushSyncCoreOptions): PushSyncCore {
  let current: SseConnection | undefined;
  let disposed = false;

  const stop = () => {
    current?.close();
    current = undefined;
  };

  const start = () => {
    stop();
    if (
      disposed ||
      !options.runtime.sse.enabled ||
      !options.runtime.session.accessToken ||
      !(options.isOnline?.() ?? true)
    ) {
      return;
    }
    let live = true;
    const connectionOptions: RuntimeSseConnectionOptions = {
      onError: () => {
        // 凭证失效由 HTTP 通道或 revoked 控制帧处理，避免重连循环重复清理会话。
      },
      onEvent: (event) => {
        // 连接被判死后（revoked / kicked）后续帧一律忽略，避免重复清理会话
        if (!live) return;
        if (event.event === 'revoked') {
          live = false;
          stop();
          void options.onExpire();
          return;
        }
        if (event.event === 'kicked') {
          live = false;
          stop();
          options.onKicked?.(parseCloseReason(event.data));
          return;
        }
        if (event.event === 'dict-changed') {
          const changed = parseDictChangedMessage(event.data);
          if (changed) {
            options.onDictChanged?.(
              changed.types,
              toDictVersionNumber(changed.version),
            );
          }
          return;
        }
        if (event.event !== 'message') return;
        const message = parsePushPayload(event.data);
        if (message) options.onMessage?.(message);
      },
    };
    current = options.runtime.sse.createConnection(connectionOptions);
  };

  options.runtime.sse.registerStopHandler(stop);

  return {
    connected: () => Boolean(current && !current.closed),
    destroy() {
      disposed = true;
      options.runtime.sse.registerStopHandler(null);
      stop();
    },
    start,
    stop,
  };
}
