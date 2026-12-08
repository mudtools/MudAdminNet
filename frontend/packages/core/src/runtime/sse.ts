import type { SseConnection, SseConnectionOptions } from '../sse/index.js';

import { buildSseUrl, createSseConnection } from '../sse/index.js';

export type RuntimeSseConnectionOptions = Omit<
  SseConnectionOptions,
  'headers' | 'url'
>;

export interface RuntimeSse {
  readonly connectionId: string;
  readonly enabled: boolean;
  createConnection: (options: RuntimeSseConnectionOptions) => SseConnection;
  destroy: () => void;
  registerStopHandler: (handler: (() => void) | null) => void;
  stopListening: () => void;
}

export interface RuntimeSseFactoryOptions {
  apiBaseUrl: string;
  clientId: string;
  connectionId: string;
  enabled: boolean;
  /** 建连 / 重连前保证令牌新鲜（静默续期），避免拿过期令牌重连后被 401 永久停连 */
  ensureFreshToken?: () => Promise<unknown>;
  getAccessToken: () => null | string;
  path?: string;
}

export function createRuntimeSse(
  options: RuntimeSseFactoryOptions,
): RuntimeSse {
  const connections = new Set<SseConnection>();
  let stopHandler: (() => void) | null = null;

  const authHeaders = () => {
    const token = options.getAccessToken();
    return token ? { Authorization: `Bearer ${token}` } : undefined;
  };

  return {
    connectionId: options.connectionId,
    enabled: options.enabled,
    createConnection(connectionOptions) {
      const connection = createSseConnection({
        ...connectionOptions,
        headers: authHeaders(),
        resolveHeaders: async () => {
          if (options.ensureFreshToken) {
            try {
              await options.ensureFreshToken();
            } catch {
              // 续期异常不阻断建连：401 会按既有语义停止重连，等令牌联动重建
            }
          }
          return authHeaders();
        },
        url: buildSseUrl({
          apiURL: options.apiBaseUrl,
          clientId: options.clientId,
          connectionId: options.connectionId,
          path: options.path,
        }),
      });
      connections.add(connection);
      return {
        close: () => {
          connection.close();
          connections.delete(connection);
        },
        get closed() {
          return connection.closed;
        },
      };
    },
    destroy: () => {
      stopHandler = null;
      connections.forEach((connection) => connection.close());
      connections.clear();
    },
    registerStopHandler: (handler) => {
      stopHandler = handler;
    },
    stopListening: () => {
      stopHandler?.();
    },
  };
}
