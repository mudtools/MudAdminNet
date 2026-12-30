import { beforeEach, describe, expect, it, vi } from 'vitest';

import { BIZ_APP_VERSION } from '@/config';

import {
  authEntryConfig,
  captchaImage,
  exchangeEntryTicket,
  login,
  logout,
} from './auth';

const http = vi.hoisted(() => ({
  get: vi.fn(),
  post: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: { http },
}));

describe('业务端登录入口', () => {
  beforeEach(() => {
    localStorage.clear();
    http.post.mockReset();
    http.get.mockReset();
  });

  it('固定业务端客户端并复用稳定设备标识', async () => {
    http.post.mockResolvedValue({ access_token: 'token' });

    await login({
      grantType: 'password',
      password: 'secret',
      username: 'user',
    });
    await login({
      grantType: 'password',
      password: 'secret',
      username: 'user',
    });

    const first = http.post.mock.calls[0]?.[1];
    const second = http.post.mock.calls[1]?.[1];
    expect(first).toMatchObject({
      clientId: 'mud-biz-2026',
      clientVersion: BIZ_APP_VERSION,
      deviceType: 'pc',
    });
    expect(first.deviceId).toMatch(/^pc-/);
    expect(second.deviceId).toBe(first.deviceId);
    expect(http.post.mock.calls[0]?.[2]).toEqual({
      encrypt: true,
      skipUnauthorizedHandler: true,
      withToken: false,
    });
  });

  it('登出跳过全局 401 处理并关闭自动错误提示', async () => {
    http.post.mockResolvedValue(undefined);

    await logout();

    expect(http.post).toHaveBeenCalledWith('/auth/logout', undefined, {
      errorMessageMode: 'none',
      skipUnauthorizedHandler: true,
    });
  });

  it('兑换入口票据时匿名提交目标端与设备信息', async () => {
    http.post.mockResolvedValue({ access_token: 'token' });

    await exchangeEntryTicket('ticket', 'pc-device');

    expect(http.post).toHaveBeenCalledWith(
      '/auth/entry/exchange',
      {
        clientVersion: BIZ_APP_VERSION,
        deviceId: 'pc-device',
        targetClientId: 'mud-biz-2026',
        ticket: 'ticket',
      },
      {
        errorMessageMode: 'none',
        skipUnauthorizedHandler: true,
        withToken: false,
      },
    );
  });

  it('读取验证码时不携带残留会话令牌', async () => {
    http.get.mockResolvedValue({
      captchaEnabled: true,
      img: 'data:image/png;base64,aa',
      uuid: 'uuid',
    });

    await captchaImage();

    expect(http.get).toHaveBeenCalledWith('/auth/code', {
      skipUnauthorizedHandler: true,
      withToken: false,
    });
  });

  it('读取公开入口配置时不携带会话令牌', async () => {
    http.post.mockResolvedValue({ enabled: true });

    await authEntryConfig({ clientId: 'mud-biz-2026', deviceType: 'pc' });

    expect(http.post).toHaveBeenCalledWith(
      '/auth/entry/config',
      { clientId: 'mud-biz-2026', deviceType: 'pc' },
      {
        errorMessageMode: 'none',
        skipUnauthorizedHandler: true,
        withToken: false,
      },
    );
  });
});
