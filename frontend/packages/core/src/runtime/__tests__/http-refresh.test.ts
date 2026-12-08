import type { AxiosAdapter } from 'axios';

import type { TokenRefreshOutcome } from '../token-refresh.js';

import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import axios from 'axios';
import { describe, expect, it, vi } from 'vitest';

import { createRuntimeHttp } from '../http.js';
import { createMemoryStorage, RuntimeSession } from '../session.js';

function createHttp(
  adapter: AxiosAdapter,
  outcome: (() => Promise<TokenRefreshOutcome>) | TokenRefreshOutcome,
) {
  const ensureFreshToken = vi.fn(async () =>
    typeof outcome === 'function' ? await outcome() : outcome,
  );
  const axiosInstance = axios.create({ adapter });
  const runtime = createRuntimeHttp({
    apiBaseUrl: 'https://api.example.test',
    axiosInstance,
    clientId: 'admin',
    clientVersion: '1.0.0',
    ensureFreshToken,
    getLocale: () => 'zh-CN',
    session: new RuntimeSession('test', createMemoryStorage()),
    showMessage: vi.fn(),
    translate: (key) => key,
  });
  return { ...runtime, ensureFreshToken };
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

  it('令牌刚被轮换（ok）时不清会话，抛出可重试的业务异常', async () => {
    const { http, setUnauthorizedHandler } = createHttp(
      unauthorizedAdapter,
      'ok',
    );
    const handler = vi.fn();
    setUnauthorizedHandler(handler);

    const error = await http.get('/protected').catch((reason) => reason);
    await Promise.resolve();

    expect(error).toBeInstanceOf(BusinessException);
    expect(error).toMatchObject({
      code: 401,
      errorCode: 'SESSION_TOKEN_ROTATED',
    });
    expect(handler).not.toHaveBeenCalled();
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
});
