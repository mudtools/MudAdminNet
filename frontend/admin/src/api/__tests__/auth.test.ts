import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  authEntryConfig,
  authEntryExchange,
  authEntryTicket,
  doLogout,
  issueBizEntryTicket,
  loginApi,
} from '../core/auth';
import { captchaImage } from '../core/captcha';

const { get, post } = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }));

vi.mock('@/hooks', () => ({
  APP_VERSION: '1.0.0',
  appConfig: { clientId: 'mud-admin-2026' },
}));

vi.mock('@/runtime', () => ({
  runtime: { http: { get, post } },
}));

describe('认证入口 API', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    localStorage.clear();
  });

  it('登录固定管理端客户端、设备类型与稳定设备标识', async () => {
    const params = {
      grantType: 'password' as const,
      password: 'password',
      username: 'admin',
    };

    await loginApi(params);
    await loginApi(params);

    const firstBody = post.mock.calls[0]?.[1];
    const secondBody = post.mock.calls[1]?.[1];
    expect(firstBody).toMatchObject({
      clientId: 'mud-admin-2026',
      deviceType: 'pc',
      grantType: 'password',
    });
    expect(firstBody.deviceId).toMatch(/^pc-/);
    expect(secondBody.deviceId).toBe(firstBody.deviceId);
    expect(post.mock.calls[0]?.[2]).toEqual({
      encrypt: true,
      skipUnauthorizedHandler: true,
      withToken: false,
    });
  });

  it('读取公开验证码时不携带会话令牌或触发全局登出', async () => {
    await captchaImage();

    expect(get).toHaveBeenCalledWith('/auth/code', {
      skipUnauthorizedHandler: true,
      withToken: false,
    });
  });

  it('登出跳过全局 401 处理并关闭自动错误提示', async () => {
    post.mockResolvedValue(undefined);

    await doLogout();

    expect(post).toHaveBeenCalledWith('/auth/logout', undefined, {
      errorMessageMode: 'none',
      skipUnauthorizedHandler: true,
    });
  });

  it('业务端免密票据绑定目标客户端与业务端设备', async () => {
    localStorage.setItem('mud:mud-biz-2026:device-id', 'pc-biz-device');
    post.mockResolvedValue({ ticket: 'ticket' });

    await issueBizEntryTicket();

    expect(post).toHaveBeenCalledWith(
      '/auth/entry/ticket',
      expect.objectContaining({
        deviceId: 'pc-biz-device',
        targetClientId: 'mud-biz-2026',
      }),
      expect.any(Object),
    );
  });

  it('封装公开配置、票据签发与兑换端点', async () => {
    await authEntryConfig({ clientId: 'mud-admin-2026', deviceType: 'pc' });
    await authEntryTicket({
      deviceId: 'web-device',
      targetClientId: 'mud-biz-2026',
    });
    await authEntryExchange({
      deviceId: 'web-device',
      targetClientId: 'mud-biz-2026',
      ticket: 'ticket',
    });

    expect(post.mock.calls.map(([url]) => url)).toEqual([
      '/auth/entry/config',
      '/auth/entry/ticket',
      '/auth/entry/exchange',
    ]);
  });
});
