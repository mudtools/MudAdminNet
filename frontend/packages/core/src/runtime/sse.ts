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
  getAccessToken: () => null | string;
  path?: string;
}

export function createRuntimeSse(
  options: RuntimeSseFactoryOptions,
): RuntimeSse {
  const connections = new Set<SseConnection>();
  let stopHandler: (() => void) | null = null;

  return {
    connectionId: options.connectionId,
    enabled: options.enabled,
    createConnection(connectionOptions) {
      const token = options.getAccessToken();
      const connection = createSseConnection({
        ...connectionOptions,
        headers: token ? { Authorization: `Bearer ${token}` } : undefined,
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
