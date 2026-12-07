import type { RuntimeHttp, RuntimeHttpOptions } from './http.js';
import type { RuntimeStorage } from './session.js';
import type { RuntimeSse } from './sse.js';
import type { TokenRefresher } from './token-refresh.js';

import { createConnectionId } from '../sse/index.js';
import { createRuntimeHttp } from './http.js';
import { RuntimeSession } from './session.js';
import { createRuntimeSse } from './sse.js';
import { createTokenRefresher } from './token-refresh.js';

export interface RuntimeOptions extends Omit<
  RuntimeHttpOptions,
  'ensureFreshToken' | 'session'
> {
  namespace: string;
  sse?: {
    enabled?: boolean;
    path?: string;
  };
  storage: RuntimeStorage;
  /**
   * access_token 自动续期配置（默认开启）。
   * 移动端已有自建续期链路时传 `false`，避免两套机制抢同一个一次性 refresh_token。
   */
  tokenRefresh?:
    | boolean
    | {
        path?: string;
        skewMs?: number;
      };
}

export interface ApplicationRuntime extends RuntimeHttp {
  clientId: string;
  destroy: () => void;
  /**
   * 令牌被静默续期（本标签轮换成功，或其他标签轮换后同步）时回调。
   * 端侧需要据此同步 store：SSE / 推送连接监听的是 store 里的令牌，不同步就会拿旧令牌重连。
   */
  setTokenRefreshedHandler?: (
    handler: ((accessToken: null | string) => void) | null,
  ) => void;
  session: RuntimeSession;
  sse: RuntimeSse;
}

export function createRuntime(options: RuntimeOptions): ApplicationRuntime {
  const { tokenRefresh, ...httpOptions } = options;
  const session = new RuntimeSession(options.namespace, options.storage);
  const refreshEnabled = tokenRefresh !== false;
  const refreshConfig = typeof tokenRefresh === 'object' ? tokenRefresh : {};

  let tokenRefreshedHandler: ((accessToken: null | string) => void) | null =
    null;

  const refresher: null | TokenRefresher = refreshEnabled
    ? createTokenRefresher({
        apiBaseUrl: options.apiBaseUrl,
        clientId: options.clientId,
        clientVersion: options.clientVersion,
        onTokenChange: (accessToken) => tokenRefreshedHandler?.(accessToken),
        path: refreshConfig.path,
        session,
        skewMs: refreshConfig.skewMs,
      })
    : null;

  const http = createRuntimeHttp({
    ...httpOptions,
    ensureFreshToken: refresher?.ensureFresh,
    session,
  });
  const sse = createRuntimeSse({
    apiBaseUrl: options.apiBaseUrl,
    clientId: options.clientId,
    connectionId: createConnectionId(),
    enabled: options.sse?.enabled ?? true,
    ensureFreshToken: refresher?.ensureFresh,
    getAccessToken: () => session.accessToken,
    path: options.sse?.path,
  });

  return {
    ...http,
    clientId: options.clientId,
    destroy: () => {
      http.setUnauthorizedHandler(null);
      refresher?.dispose();
      sse.destroy();
    },
    session,
    setTokenRefreshedHandler: (handler) => {
      tokenRefreshedHandler = handler;
    },
    sse,
  };
}
