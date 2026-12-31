import { describe, expect, it, vi } from 'vitest';

import { createMemoryStorage, RuntimeSession } from '../session.js';
import { createTokenRefresher } from '../token-refresh.js';

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    headers: { 'content-type': 'application/json' },
    status,
  });
}

function successBody(access = 'new-access') {
  return {
    code: 200,
    data: {
      access_token: access,
      expire_in: 1800,
      refresh_expire_in: 3600,
      refresh_token: 'r2',
    },
  };
}

/** 会话已临近过期（30 秒后到期 < 默认 60 秒阈值），据此触发续期 */
function nearExpirySession() {
  const storage = createMemoryStorage();
  const session = new RuntimeSession('test', storage);
  session.applyLoginResult({
    access_token: 'old-access',
    expire_in: 30,
    refresh_expire_in: 3600,
    refresh_token: 'r1',
  });
  return { session, storage };
}

type Fetcher = (
  url: RequestInfo | URL,
  init?: RequestInit,
) => Promise<Response>;

describe('令牌静默续期', () => {
  it('临近过期时用 refresh_token 轮换，并把新令牌落盘', async () => {
    const { session, storage } = nearExpirySession();
    const fetcher = vi.fn<Fetcher>(async () => jsonResponse(successBody()));
    const onTokenChange = vi.fn();

    const outcome = await createTokenRefresher({
      apiBaseUrl: 'https://api.example.test/',
      clientId: 'mud-admin-2026',
      clientVersion: '1.0.0',
      fetchImpl: fetcher,
      onTokenChange,
      session,
    }).ensureFresh();

    expect(outcome).toBe('ok');
    expect(session.accessToken).toBe('new-access');
    expect(session.refreshToken).toBe('r2');
    expect(storage.getItem('mud:test:access-token')).toBe('new-access');
    expect(storage.getItem('mud:test:refresh-token')).toBe('r2');
    expect(onTokenChange).toHaveBeenCalledWith('new-access');

    expect(fetcher).toHaveBeenCalledTimes(1);
    const [url, init] = fetcher.mock.calls[0] ?? [];
    expect(String(url)).toBe('https://api.example.test/auth/refresh');
    expect(init?.method).toBe('POST');
    expect(init?.headers).toMatchObject({ ClientID: 'mud-admin-2026' });
    expect(JSON.parse(String(init?.body))).toEqual({
      client_version: '1.0.0',
      refresh_token: 'r1',
    });
  });

  it('令牌仍然新鲜时既不请求也不轮换', async () => {
    const storage = createMemoryStorage();
    const session = new RuntimeSession('test', storage);
    session.applyLoginResult({
      access_token: 'fresh',
      expire_in: 3600,
      refresh_expire_in: 7200,
      refresh_token: 'r1',
    });
    const fetcher = vi.fn<Fetcher>(async () => jsonResponse(successBody()));

    const outcome = await createTokenRefresher({
      apiBaseUrl: 'https://api.example.test',
      clientId: 'admin',
      clientVersion: '1.0.0',
      fetchImpl: fetcher,
      session,
    }).ensureFresh();

    expect(outcome).toBe('ok');
    expect(fetcher).not.toHaveBeenCalled();
    expect(session.accessToken).toBe('fresh');
  });

  it('并发请求只触发一次轮换（refresh_token 一次性使用）', async () => {
    const { session } = nearExpirySession();
    const fetcher = vi.fn<Fetcher>(
      async () =>
        await new Promise<Response>((resolve) => {
          setTimeout(() => resolve(jsonResponse(successBody())), 5);
        }),
    );
    const refresher = createTokenRefresher({
      apiBaseUrl: 'https://api.example.test',
      clientId: 'admin',
      clientVersion: '1.0.0',
      fetchImpl: fetcher,
      session,
    });

    const results = await Promise.all([
      refresher.ensureFresh(),
      refresher.ensureFresh({ force: true }),
      refresher.ensureFresh(),
    ]);

    expect(results).toEqual(['ok', 'ok', 'ok']);
    expect(fetcher).toHaveBeenCalledTimes(1);
  });

  it('服务端明确拒绝 refresh_token 时返回 rejected', async () => {
    const { session } = nearExpirySession();
    const fetcher = vi.fn<Fetcher>(async () =>
      jsonResponse({ code: 401, msg: '刷新令牌无效或已使用' }),
    );

    const outcome = await createTokenRefresher({
      apiBaseUrl: 'https://api.example.test',
      clientId: 'admin',
      clientVersion: '1.0.0',
      fetchImpl: fetcher,
      session,
    }).ensureFresh();

    expect(outcome).toBe('rejected');
    // 拒绝不等于本端要立刻清令牌：由 401 分支统一决定（可能已被其他标签轮换）
    expect(session.accessToken).toBe('old-access');
  });

  it('传输失败 / 服务端 5xx 视为暂时不可用，不能丢令牌', async () => {
    const { session } = nearExpirySession();
    const offline = vi.fn<Fetcher>(async () => {
      throw new TypeError('Failed to fetch');
    });
    expect(
      await createTokenRefresher({
        apiBaseUrl: 'https://api.example.test',
        clientId: 'admin',
        clientVersion: '1.0.0',
        fetchImpl: offline,
        session,
      }).ensureFresh(),
    ).toBe('network');

    const unavailable = vi.fn<Fetcher>(
      async () => new Response('boom', { status: 503 }),
    );
    expect(
      await createTokenRefresher({
        apiBaseUrl: 'https://api.example.test',
        clientId: 'admin',
        clientVersion: '1.0.0',
        fetchImpl: unavailable,
        session,
      }).ensureFresh(),
    ).toBe('network');

    expect(session.accessToken).toBe('old-access');
    expect(session.refreshToken).toBe('r1');
  });

  it('refresh_token 已过期时不发请求，交由调用方登出', async () => {
    const { session } = nearExpirySession();
    const fetcher = vi.fn<Fetcher>(async () => jsonResponse(successBody()));

    const outcome = await createTokenRefresher({
      apiBaseUrl: 'https://api.example.test',
      clientId: 'admin',
      clientVersion: '1.0.0',
      fetchImpl: fetcher,
      // 把「当前时间」推到 refresh_token 过期之后
      now: () => Date.now() + 7_200_000,
      session,
    }).ensureFresh();

    expect(outcome).toBe('skipped');
    expect(fetcher).not.toHaveBeenCalled();
  });

  it('并发轮换竞争失败后，用最新 refresh_token 再试一次', async () => {
    const { session } = nearExpirySession();
    const fetcher = vi.fn<Fetcher>(async (_url, init) => {
      const body = JSON.parse(String(init?.body)) as { refresh_token: string };
      if (body.refresh_token === 'r1') {
        // 另一个标签刚用掉了 r1：服务端拒绝，同时最新令牌已写入存储
        session.setRefreshToken('r9', 3600);
        return jsonResponse({ code: 401, msg: '刷新令牌无效或已使用' });
      }
      return jsonResponse(successBody('from-r9'));
    });

    const outcome = await createTokenRefresher({
      apiBaseUrl: 'https://api.example.test',
      clientId: 'admin',
      clientVersion: '1.0.0',
      fetchImpl: fetcher,
      session,
    }).ensureFresh();

    expect(outcome).toBe('ok');
    expect(session.accessToken).toBe('from-r9');
    expect(session.refreshToken).toBe('r2');
    expect(fetcher).toHaveBeenCalledTimes(2);
  });

  it('跨标签通道广播新令牌并接收其他标签的轮换结果', async () => {
    class FakeBroadcastChannel {
      static instances: FakeBroadcastChannel[] = [];
      closed = false;
      onmessage: ((event: MessageEvent) => void) | null = null;
      posted: unknown[] = [];
      constructor(readonly name: string) {
        FakeBroadcastChannel.instances.push(this);
      }
      close() {
        this.closed = true;
      }
      postMessage(data: unknown) {
        this.posted.push(data);
      }
    }
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
    try {
      const { session } = nearExpirySession();
      const fetcher = vi.fn<Fetcher>(async () =>
        jsonResponse(successBody('local-new')),
      );
      const onTokenChange = vi.fn();
      const refresher = createTokenRefresher({
        apiBaseUrl: 'https://api.example.test',
        clientId: 'admin',
        clientVersion: '1.0.0',
        fetchImpl: fetcher,
        onTokenChange,
        session,
      });
      const channel = FakeBroadcastChannel.instances[0];
      expect(channel?.name).toBe('mud-session-tokens:test');

      await expect(refresher.ensureFresh()).resolves.toBe('ok');
      expect(channel?.posted).toEqual([
        {
          payload: {
            access_token: 'local-new',
            expire_in: 1800,
            refresh_expire_in: 3600,
            refresh_token: 'r2',
          },
          type: 'tokens',
        },
      ]);

      channel?.onmessage?.({
        data: {
          payload: {
            access_token: 'remote-new',
            expire_in: 1800,
            refresh_expire_in: 3600,
            refresh_token: 'remote-r',
          },
          type: 'tokens',
        },
      } as MessageEvent);
      expect(session.accessToken).toBe('remote-new');
      expect(session.refreshToken).toBe('remote-r');
      expect(onTokenChange).toHaveBeenLastCalledWith('remote-new');

      // 非 tokens 类型消息忽略
      session.applyLoginResult({
        access_token: 'keep',
        expire_in: 1800,
        refresh_token: 'keep-r',
        refresh_expire_in: 3600,
      });
      channel?.onmessage?.({ data: { type: 'other' } } as MessageEvent);
      expect(session.accessToken).toBe('keep');

      refresher.dispose();
      expect(channel?.closed).toBe(true);
      expect(channel?.onmessage).toBeNull();
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('HTTP 429/5xx 视为暂时不可用，业务码 403 视为被拒绝', async () => {
    const { session } = nearExpirySession();
    const fetcher = vi
      .fn<Fetcher>()
      .mockResolvedValueOnce(jsonResponse({}, 429))
      .mockResolvedValueOnce(jsonResponse({}, 503))
      .mockResolvedValueOnce(jsonResponse({ code: 403, msg: '禁止' }));
    const refresher = createTokenRefresher({
      apiBaseUrl: 'https://api.example.test',
      clientId: 'admin',
      clientVersion: '1.0.0',
      fetchImpl: fetcher,
      session,
    });

    await expect(refresher.ensureFresh({ force: true })).resolves.toBe(
      'network',
    );
    await expect(refresher.ensureFresh({ force: true })).resolves.toBe(
      'network',
    );
    await expect(refresher.ensureFresh({ force: true })).resolves.toBe(
      'rejected',
    );
    expect(session.accessToken).toBe('old-access');
  });

  it('ensureFresh 永不抛错：存储写入异常按 network 返回', async () => {
    const { session, storage } = nearExpirySession();
    const fetcher = vi.fn<Fetcher>(async () =>
      jsonResponse(successBody('cannot-save')),
    );
    const refresher = createTokenRefresher({
      apiBaseUrl: 'https://api.example.test',
      clientId: 'admin',
      clientVersion: '1.0.0',
      fetchImpl: fetcher,
      session,
    });
    storage.setItem = () => {
      throw new Error('quota exceeded');
    };

    await expect(refresher.ensureFresh({ force: true })).resolves.toBe(
      'network',
    );
  });

  it('锁 API 拒绝时 ensureFresh 不抛错且不发起请求', async () => {
    const { session } = nearExpirySession();
    const fetcher = vi.fn<Fetcher>(async () => jsonResponse(successBody()));
    const originalLocks = navigator.locks;
    Object.defineProperty(navigator, 'locks', {
      configurable: true,
      value: { request: () => Promise.reject(new Error('lock denied')) },
    });
    try {
      const refresher = createTokenRefresher({
        apiBaseUrl: 'https://api.example.test',
        clientId: 'admin',
        clientVersion: '1.0.0',
        fetchImpl: fetcher,
        session,
      });
      await expect(refresher.ensureFresh({ force: true })).resolves.toBe(
        'network',
      );
      expect(fetcher).not.toHaveBeenCalled();
    } finally {
      Object.defineProperty(navigator, 'locks', {
        configurable: true,
        value: originalLocks,
      });
    }
  });
});
