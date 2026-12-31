import type { AxiosAdapter, InternalAxiosRequestConfig } from 'axios';

import type { TokenRefreshOutcome } from '../token-refresh.js';

import { UnauthorizedException } from '@mud/contracts/http';
import { RsaEncryption } from '@mud/foundation';
import axios from 'axios';
import { describe, expect, it, vi } from 'vitest';

import { createRuntimeHttp } from '../http.js';
import { createMemoryStorage, RuntimeSession } from '../session.js';

function createHttp(
  adapter: AxiosAdapter,
  outcome: (() => Promise<TokenRefreshOutcome>) | TokenRefreshOutcome,
  setup: {
    accessToken?: string;
    encryption?: { enabled: boolean; publicKey: string };
    onEnsureFresh?: (options?: { force?: boolean }) => void;
    rotateTo?: string;
  } = {},
) {
  const session = new RuntimeSession('test', createMemoryStorage());
  if (setup.accessToken) {
    session.setAccessToken(setup.accessToken);
  }
  const ensureFreshToken = vi.fn(async (options?: { force?: boolean }) => {
    if (options?.force && setup.rotateTo) {
      session.setAccessToken(setup.rotateTo);
    }
    setup.onEnsureFresh?.(options);
    return typeof outcome === 'function' ? await outcome() : outcome;
  });
  const axiosInstance = axios.create({ adapter });
  const runtime = createRuntimeHttp({
    apiBaseUrl: 'https://api.example.test',
    axiosInstance,
    clientId: 'admin',
    clientVersion: '1.0.0',
    encryption: setup.encryption,
    ensureFreshToken,
    getLocale: () => 'zh-CN',
    session,
    showMessage: vi.fn(),
    translate: (key) => key,
  });
  return { ...runtime, ensureFreshToken, session };
}

const unauthorizedAdapter: AxiosAdapter = async (config) => ({
  config,
  data: { code: 401, data: null, msg: '未登录或登录已过期' },
  headers: {},
  status: 200,
  statusText: 'OK',
});

describe('401 与会话续期的联动', () => {
  it('没有 refresh_token（skipped）时才真正登出', async () => {
    const { http, setUnauthorizedHandler } = createHttp(
      unauthorizedAdapter,
      'skipped',
    );
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(http.get('/protected')).rejects.toBeInstanceOf(
      UnauthorizedException,
    );
    await vi.waitFor(() => expect(handler).toHaveBeenCalledTimes(1));
  });

  it('续期因网络/服务端故障未完成时保留会话，不触发登出', async () => {
    const { http, setUnauthorizedHandler } = createHttp(
      unauthorizedAdapter,
      'network',
    );
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(http.get('/protected')).rejects.toMatchObject({ code: 503 });
    await Promise.resolve();

    expect(handler).not.toHaveBeenCalled();
  });

  it('令牌续期成功（ok）后自动重放一次，调用方拿到成功结果且不登出', async () => {
    const requests: InternalAxiosRequestConfig[] = [];
    const adapter: AxiosAdapter = async (config) => {
      requests.push(config);
      const isFresh = config.headers.get('Authorization') === 'Bearer fresh';
      return {
        config,
        data: isFresh
          ? { code: 200, data: 'ok', msg: 'ok' }
          : {
              code: 401,
              data: null,
              msg: "The token expired at '12/15/2026'.",
            },
        headers: {},
        status: 200,
        statusText: 'OK',
      };
    };
    const { http, setUnauthorizedHandler } = createHttp(adapter, 'ok', {
      accessToken: 'stale',
      rotateTo: 'fresh',
    });
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(http.get('/protected')).resolves.toBe('ok');
    await Promise.resolve();

    expect(handler).not.toHaveBeenCalled();
    expect(
      requests.map((request) => request.headers.get('Authorization')),
    ).toEqual(['Bearer stale', 'Bearer fresh']);
  });

  it('重放后仍返回 401 时只强制续期一次并真正登出', async () => {
    const { http, ensureFreshToken, setUnauthorizedHandler } = createHttp(
      unauthorizedAdapter,
      'ok',
    );
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(http.get('/protected')).rejects.toBeInstanceOf(
      UnauthorizedException,
    );
    await vi.waitFor(() => expect(handler).toHaveBeenCalledTimes(1));
    expect(
      ensureFreshToken.mock.calls.filter(
        ([options]) => options?.force === true,
      ),
    ).toHaveLength(1);
  });

  it('POST 重放保留方法、请求体与幂等键', async () => {
    const requests: InternalAxiosRequestConfig[] = [];
    const adapter: AxiosAdapter = async (config) => {
      requests.push(config);
      const isFresh = config.headers.get('Authorization') === 'Bearer fresh';
      return {
        config,
        data: isFresh
          ? { code: 200, data: 'saved', msg: 'ok' }
          : { code: 401, data: null, msg: '登录已过期' },
        headers: {},
        status: 200,
        statusText: 'OK',
      };
    };
    const { http } = createHttp(adapter, 'ok', {
      accessToken: 'stale',
      rotateTo: 'fresh',
    });

    await expect(
      http.post('/items', { name: 'a' }, { idempotencyKey: 'idem-1' }),
    ).resolves.toBe('saved');

    expect(requests).toHaveLength(2);
    expect(requests[1]?.method?.toUpperCase()).toBe('POST');
    expect(String(requests[1]?.url)).toContain('/items');
    expect(JSON.parse(String(requests[1]?.data))).toEqual({ name: 'a' });
    expect(requests[1]?.headers.get('Idempotency-Key')).toBe('idem-1');
  });

  it('加密请求重放时不二次加密，沿用首轮请求体与 encrypt-key', async () => {
    const encrypt = vi
      .spyOn(RsaEncryption.prototype, 'encrypt')
      .mockReturnValue('encrypted-key');
    const requests: InternalAxiosRequestConfig[] = [];
    let call = 0;
    const adapter: AxiosAdapter = async (config) => {
      requests.push(config);
      call += 1;
      return {
        config,
        data:
          call === 1
            ? { code: 401, data: null, msg: '登录已过期' }
            : { code: 200, data: 'ok', msg: 'ok' },
        headers: {},
        status: 200,
        statusText: 'OK',
      };
    };
    const { http } = createHttp(adapter, 'ok', {
      accessToken: 'stale',
      encryption: { enabled: true, publicKey: 'public-key' },
      rotateTo: 'fresh',
    });

    await expect(
      http.post('/encrypted', { value: 1 }, { encrypt: true }),
    ).resolves.toBe('ok');

    expect(encrypt).toHaveBeenCalledTimes(1);
    expect(requests).toHaveLength(2);
    expect(requests[1]?.data).toBe(requests[0]?.data);
    expect(requests[1]?.headers.get('encrypt-key')).toBe('encrypted-key');

    encrypt.mockRestore();
  });

  it('请求前先续期，续期失败也照常发出请求（由 401 分支统一判定）', async () => {
    const requests: string[] = [];
    const { http, ensureFreshToken } = createHttp(async (config) => {
      requests.push(String(config.url));
      return {
        config,
        data: { code: 200, data: 'ok', msg: 'ok' },
        headers: {},
        status: 200,
        statusText: 'OK',
      };
    }, 'network');

    await http.get('/business');

    expect(ensureFreshToken).toHaveBeenCalledTimes(1);
    expect(requests).toEqual(['/business']);
  });

  it('自证身份的请求（登出等）不参与续期', async () => {
    const { http, ensureFreshToken } = createHttp(
      async (config) => ({
        config,
        data: { code: 200, data: null, msg: 'ok' },
        headers: {},
        status: 200,
        statusText: 'OK',
      }),
      'ok',
    );

    await http.post('/auth/logout', undefined, {
      skipUnauthorizedHandler: true,
    });

    expect(ensureFreshToken).not.toHaveBeenCalled();
  });

  it('续期入口自身抛错时按网络故障保留会话，不触发登出', async () => {
    const { http, setUnauthorizedHandler } = createHttp(
      unauthorizedAdapter,
      () => Promise.reject(new Error('refresh crashed')),
    );
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    await expect(http.get('/protected')).rejects.toMatchObject({ code: 503 });
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(handler).not.toHaveBeenCalled();
  });
});
