import type { RuntimeSession, RuntimeTokenPayload } from './session.js';

import { BUSINESS_SUCCESS_CODE, UNAUTHORIZED_CODE } from '@mud/foundation';

import { DEFAULT_TOKEN_REFRESH_SKEW_MS } from './session.js';

/**
 * 续期结果：
 * - `ok`：令牌新鲜，或刚完成轮换，可以继续请求；
 * - `skipped`：本端没有可用 refresh_token（等价于旧行为），由 401 分支清会话；
 * - `rejected`：服务端明确拒绝 refresh_token（已使用 / 过期 / 会话被撤销），应清会话；
 * - `network`：传输失败或服务端暂时不可用，**不得**清会话，否则一次网络抖动就会把人踢下线。
 */
export type TokenRefreshOutcome = 'network' | 'ok' | 'rejected' | 'skipped';

export interface TokenRefreshOptions {
  apiBaseUrl: string;
  clientId: string;
  clientVersion: string;
  /** 令牌变更回调（本标签轮换成功 / 其他标签同步）：端侧据此刷新 store 并重连实时通道 */
  onTokenChange?: (accessToken: null | string) => void;
  /** 刷新端点，默认 `/auth/refresh` */
  path?: string;
  session: RuntimeSession;
  /** 提前续期阈值（毫秒） */
  skewMs?: number;
  /** 测试注入 */
  fetchImpl?: typeof fetch;
  now?: () => number;
}

export interface TokenRefresher {
  /**
   * 保证 access_token 可用：临近过期（或 `force`）时执行一次单飞续期。
   * 永不抛错——续期失败由返回的 `outcome` 表达，调用方各自决定去留。
   */
  ensureFresh: (options?: { force?: boolean }) => Promise<TokenRefreshOutcome>;
  /** 释放跨标签通道（页面销毁时调用） */
  dispose: () => void;
}

/** 跨标签防并发：同一时刻只允许一个标签执行 refresh（refresh_token 一次性使用） */
const LOCK_PREFIX = 'mud-token-refresh:';
const CHANNEL_PREFIX = 'mud-session-tokens:';

interface TokenBroadcast {
  payload: RuntimeTokenPayload;
  type: 'tokens';
}

interface ErrorPayload {
  code?: number;
  data?: null | RuntimeTokenPayload;
  msg?: string;
}

/**
 * 访问令牌静默续期。
 *
 * 为什么必须做：
 * 后端 access_token 有效期取 `min(active_timeout, timeout)`（管理端默认 30 分钟），
 * 且服务端不提供滑动续期——只持有 access_token 的端侧会在登录后固定时刻被踢回登录页，
 * 与「有没有在操作」无关。补上 refresh 轮换后，会话生命周期才对齐 refresh_token 的有效期。
 *
 * 为什么单独走 `fetch` 而不复用 alova 实例：
 * 刷新本身是匿名端点，走独立通道可以避免与业务请求的 401/重试链路互相递归。
 */
export function createTokenRefresher(
  options: TokenRefreshOptions,
): TokenRefresher {
  const { clientId, clientVersion, session } = options;
  const now = options.now ?? (() => Date.now());
  const path = options.path ?? '/auth/refresh';
  const skewMs = options.skewMs ?? DEFAULT_TOKEN_REFRESH_SKEW_MS;
  const url = `${options.apiBaseUrl.replace(/\/+$/, '')}${path}`;
  const doFetch =
    options.fetchImpl ??
    (typeof fetch === 'function' ? fetch.bind(globalThis) : undefined);

  let inflight: null | Promise<TokenRefreshOutcome> = null;
  let channel: BroadcastChannel | null = null;

  // 跨标签同步：一个标签轮换成功后，其他标签必须立刻换用新令牌，
  // 否则它们手里的旧 access_token 已被服务端删除会话，下一次请求就是 401。
  if (typeof window !== 'undefined' && 'BroadcastChannel' in window) {
    try {
      channel = new BroadcastChannel(`${CHANNEL_PREFIX}${session.namespace}`);
      channel.onmessage = (event: MessageEvent<TokenBroadcast>) => {
        const message = event.data;
        if (message?.type !== 'tokens' || !message.payload?.access_token) {
          return;
        }
        session.applyRemoteTokens(message.payload);
        options.onTokenChange?.(session.accessToken);
      };
    } catch {
      channel = null;
    }
  }

  const broadcast = (payload: RuntimeTokenPayload) => {
    try {
      channel?.postMessage({
        payload,
        type: 'tokens',
      } satisfies TokenBroadcast);
    } catch {
      // 通道异常不影响本标签已完成的轮换
    }
  };

  const request = async (
    refreshToken: string,
  ): Promise<TokenRefreshOutcome> => {
    if (!doFetch) {
      return 'network';
    }

    let response: Response;
    try {
      response = await doFetch(url, {
        body: JSON.stringify({
          client_version: clientVersion,
          refresh_token: refreshToken,
        }),
        cache: 'no-store',
        headers: {
          Accept: 'application/json',
          ClientID: clientId,
          'Content-Type': 'application/json;charset=utf-8',
          'X-Client-Version': clientVersion,
        },
        method: 'POST',
      });
    } catch {
      return 'network';
    }

    if (!response.ok) {
      // 429（限流）与 5xx 属于暂时不可用；4xx 才是凭证被拒
      return response.status >= 500 || response.status === 429
        ? 'network'
        : 'rejected';
    }

    let payload: ErrorPayload | null;
    try {
      payload = (await response.json()) as ErrorPayload;
    } catch {
      return 'network';
    }
    if (!payload || typeof payload.code !== 'number') {
      return 'network';
    }

    if (payload.code === BUSINESS_SUCCESS_CODE && payload.data?.access_token) {
      const tokens = payload.data;
      session.applyLoginResult(tokens);
      broadcast({
        access_token: tokens.access_token,
        expire_in: tokens.expire_in,
        refresh_expire_in: tokens.refresh_expire_in,
        refresh_token: tokens.refresh_token,
      });
      options.onTokenChange?.(session.accessToken);
      return 'ok';
    }

    if (payload.code === UNAUTHORIZED_CODE || payload.code === 403) {
      return 'rejected';
    }
    // 其余业务错误无法判定会话是否仍然有效：按「暂时不可用」保守处理，不踢人
    return 'network';
  };

  const execute = async (force: boolean): Promise<TokenRefreshOutcome> => {
    // 进入临界区后先对齐存储：可能刚被其他标签轮换过
    session.syncFromStorage();
    if (!force && !session.needsRefresh(now(), skewMs)) {
      return 'ok';
    }
    if (!session.hasValidRefreshToken(now())) {
      return 'skipped';
    }

    const usedToken = session.refreshToken;
    if (!usedToken) {
      return 'skipped';
    }

    const first = await request(usedToken);
    if (first !== 'rejected') {
      return first;
    }

    // 被拒绝但仍持有「另一个」refresh_token：说明是并发轮换的竞争方，用最新令牌重试一次
    session.syncFromStorage();
    const latest = session.refreshToken;
    if (
      !latest ||
      latest === usedToken ||
      !session.hasValidRefreshToken(now())
    ) {
      return 'rejected';
    }
    return request(latest);
  };

  const withLock = <T>(task: () => Promise<T>): Promise<T> => {
    const locks =
      typeof navigator !== 'undefined'
        ? (navigator as Navigator & { locks?: LockManager }).locks
        : undefined;
    if (!locks?.request) {
      return task();
    }
    try {
      return locks.request(
        `${LOCK_PREFIX}${session.namespace}`,
        task,
      ) as Promise<T>;
    } catch {
      return task();
    }
  };

  return {
    dispose() {
      if (channel) {
        channel.onmessage = null;
        channel.close();
        channel = null;
      }
      inflight = null;
    },
    ensureFresh(refreshOptions) {
      const force = refreshOptions?.force === true;
      if (!session.hasValidRefreshToken(now())) {
        return Promise.resolve('skipped');
      }
      if (!force && !session.needsRefresh(now(), skewMs)) {
        return Promise.resolve('ok');
      }
      if (inflight) {
        return inflight;
      }

      const task = (async (): Promise<TokenRefreshOutcome> => {
        try {
          return await withLock(() => execute(force));
        } catch {
          // 续期链路永不抛错：锁 API 拒绝或存储异常统一按暂时不可用保守处理
          return 'network';
        }
      })();
      inflight = task;
      void task.finally(() => {
        if (inflight === task) {
          inflight = null;
        }
      });
      return task;
    },
  };
}
