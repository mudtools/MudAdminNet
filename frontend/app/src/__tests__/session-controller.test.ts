import type { LoginResult, MobileApi } from '@/api/client';
import type { UserInfoResponse } from '@mud/contracts';
import type { ApplicationRuntime } from '@mud/core';

import type { Router } from 'vue-router';

import { mapUserInfo } from '@/api/client';
import { createSessionController } from '@/session/controller';
import { createAppEventBus } from '@/utils/event-bus';
import { UnauthorizedException } from '@mud/contracts/http';
import { createMemoryStorage } from '@mud/core';
import { cacheItems, clearSelectorCache, readCachedItem } from '@mud/selectors';
import { useUserStore } from '@mud/stores';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const userInfo: UserInfoResponse = {
  permissions: ['workflow:task:edit'],
  roles: ['mobile'],
  user: {
    nickName: '移动用户',
    userId: '1',
    userName: 'mobile-user',
  },
};

const loginResult: LoginResult = {
  access_token: 'access-token',
  client_id: 'mud-app-2026',
  expire_in: 3600,
  refresh_expire_in: 7200,
  refresh_token: 'refresh-token',
};

function createHarness(options: { beforeLogout?: () => Promise<void> } = {}) {
  const storage = createMemoryStorage();
  const accessToken = { value: null as null | string };
  const clearAccessToken = vi.fn(() => {
    accessToken.value = null;
  });
  const runtime = {
    session: {
      get accessToken() {
        return accessToken.value;
      },
      clear: clearAccessToken,
      setAccessToken: (value: string) => {
        accessToken.value = value;
      },
    },
    sse: { stopListening: vi.fn() },
  } as unknown as ApplicationRuntime;
  const api = {
    getInfo: vi.fn(),
    login: vi.fn(),
    logout: vi.fn(),
    refreshToken: vi.fn(),
  } as unknown as MobileApi;
  const router = { replace: vi.fn() } as unknown as Router;
  const pinia = createPinia();
  setActivePinia(pinia);
  const eventBus = createAppEventBus();
  const controller = createSessionController({
    api,
    beforeLogout: options.beforeLogout,
    eventBus,
    namespace: 'test-app',
    pinia,
    router,
    runtime,
    storage,
  });
  return {
    accessToken,
    api,
    clearAccessToken,
    controller,
    eventBus,
    pinia,
    router,
    runtime,
    storage,
  };
}

describe('移动端会话控制器', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    clearSelectorCache();
  });

  it('读取用户信息失败时撤销半登录会话并清理刷新令牌', async () => {
    const harness = createHarness();
    vi.mocked(harness.api.login).mockResolvedValue(loginResult);
    vi.mocked(harness.api.getInfo).mockRejectedValue(
      new Error('读取用户信息失败'),
    );
    vi.mocked(harness.api.logout).mockResolvedValue(undefined);

    await expect(
      harness.controller.login({ password: 'secret', username: 'mobile-user' }),
    ).rejects.toThrow('读取用户信息失败');

    expect(harness.api.logout).toHaveBeenCalledTimes(1);
    expect(harness.controller.authenticated).toBe(false);
    expect(harness.controller.refreshToken).toBeNull();
    expect(harness.controller.refreshExpireIn).toBeNull();
    expect(harness.controller.userInfo).toBeNull();
    expect(harness.router.replace).not.toHaveBeenCalled();
  });

  it('刷新令牌写入失败时撤销已写入的半登录会话', async () => {
    const harness = createHarness();
    vi.mocked(harness.api.login).mockResolvedValue(loginResult);
    vi.mocked(harness.api.logout).mockResolvedValue(undefined);
    const setItem = harness.storage.setItem.bind(harness.storage);
    vi.spyOn(harness.storage, 'setItem').mockImplementation((key, value) => {
      if (key === 'refresh-token') throw new Error('存储不可用');
      setItem(key, value);
    });

    await expect(
      harness.controller.login({ password: 'secret', username: 'mobile-user' }),
    ).rejects.toThrow('存储不可用');

    expect(harness.api.getInfo).not.toHaveBeenCalled();
    expect(harness.api.logout).toHaveBeenCalledTimes(1);
    expect(harness.controller.authenticated).toBe(false);
    expect(harness.controller.refreshToken).toBeNull();
    expect(harness.controller.refreshExpireIn).toBeNull();
  });

  it('getInfo 401 已由 runtime 清会话时不再二次调用 logout', async () => {
    const harness = createHarness();
    vi.mocked(harness.api.login).mockResolvedValue(loginResult);
    vi.mocked(harness.api.getInfo).mockImplementation(async () => {
      harness.runtime.session.clear();
      throw new UnauthorizedException('登录状态已失效');
    });

    await expect(
      harness.controller.login({ password: 'secret', username: 'mobile-user' }),
    ).rejects.toThrow('登录状态已失效，请重新登录');

    expect(harness.api.logout).not.toHaveBeenCalled();
    expect(harness.controller.authenticated).toBe(false);
    expect(harness.controller.loginExpired).toBe(true);
    expect(harness.controller.refreshToken).toBeNull();
    expect(harness.runtime.sse.stopListening).toHaveBeenCalled();
  });

  it('半登录会话撤销失败时仍清理本地并给出明确提示', async () => {
    const harness = createHarness();
    vi.mocked(harness.api.login).mockResolvedValue(loginResult);
    vi.mocked(harness.api.getInfo).mockRejectedValue(new Error('初始化失败'));
    vi.mocked(harness.api.logout).mockRejectedValue(new Error('网络不可用'));

    await expect(
      harness.controller.login({ password: 'secret', username: 'mobile-user' }),
    ).rejects.toThrow('服务端会话撤销失败');

    expect(harness.controller.authenticated).toBe(false);
    expect(harness.controller.refreshToken).toBeNull();
  });

  it('半登录会话撤销返回 401 时不额外报告撤销失败', async () => {
    const harness = createHarness();
    vi.mocked(harness.api.login).mockResolvedValue(loginResult);
    vi.mocked(harness.api.getInfo).mockRejectedValue(new Error('初始化失败'));
    vi.mocked(harness.api.logout).mockRejectedValue(
      new UnauthorizedException('会话已不存在'),
    );

    const error = await harness.controller
      .login({ password: 'secret', username: 'mobile-user' })
      .catch((reason: unknown) => reason);

    expect(error).toBeInstanceOf(Error);
    expect((error as Error).message).toContain('初始化失败');
    expect((error as Error).message).not.toContain('服务端会话撤销失败');
    expect(harness.controller.authenticated).toBe(false);
    expect(harness.controller.refreshToken).toBeNull();
  });

  it('退出接口 401 视为已登出且不报告撤销失败', async () => {
    const harness = createHarness();
    harness.runtime.session.setAccessToken('access-token');
    harness.storage.setItem('refresh-token', 'refresh-token');
    vi.mocked(harness.api.logout).mockRejectedValue(
      new UnauthorizedException('会话已不存在'),
    );

    await expect(harness.controller.logout()).resolves.toBeUndefined();

    expect(harness.controller.authenticated).toBe(false);
    expect(harness.controller.refreshToken).toBeNull();
    expect(harness.controller.userInfo).toBeNull();
    expect(harness.router.replace).toHaveBeenCalledWith({ name: 'login' });
  });

  it('退出登录时清空选择器会话缓存', async () => {
    const harness = createHarness();
    harness.runtime.session.setAccessToken('access-token');
    vi.mocked(harness.api.logout).mockResolvedValue(undefined);
    cacheItems('admin-user', [{ key: '1', label: '上一个账号' }]);

    await harness.controller.logout();

    expect(readCachedItem('admin-user', '1')).toBeUndefined();
  });

  it('退出接口失败仍完成 SSE、本地与原生清理并跳转登录页', async () => {
    const order: string[] = [];
    const harness = createHarness({
      beforeLogout: async () => {
        order.push('native');
      },
    });
    harness.runtime.session.setAccessToken('access-token');
    harness.storage.setItem('refresh-token', 'refresh-token');
    useUserStore(harness.pinia).setUserInfo(mapUserInfo(userInfo));
    vi.mocked(harness.api.logout).mockImplementation(async () => {
      order.push('server');
      throw new Error('服务端不可用，令牌 access-token / refresh-token');
    });
    vi.spyOn(harness.runtime.session, 'clear').mockImplementation(() => {
      order.push('local');
      harness.accessToken.value = null;
    });
    vi.mocked(harness.router.replace).mockImplementation(async () => {
      order.push('login');
      return undefined as never;
    });

    const error = await harness.controller
      .logout()
      .catch((reason: unknown) => reason);

    expect(error).toBeInstanceOf(Error);
    expect((error as Error).message).toContain('服务端会话撤销失败');
    expect((error as Error).message).toContain('本端会话已清理');
    expect((error as Error).message).not.toContain('access-token');
    expect((error as Error).message).not.toContain('refresh-token');
    expect(order).toEqual(['native', 'server', 'local', 'login']);
    expect(harness.runtime.sse.stopListening).toHaveBeenCalledTimes(1);
    expect(harness.controller.authenticated).toBe(false);
    expect(harness.controller.refreshToken).toBeNull();
    expect(harness.controller.userInfo).toBeNull();
  });

  it('设备推送注销失败不阻止服务端撤销、本地清理与登录页跳转', async () => {
    const harness = createHarness({
      beforeLogout: async () => {
        throw new Error('推送接口失败 native-push-token');
      },
    });
    harness.runtime.session.setAccessToken('access-token');
    vi.mocked(harness.api.logout).mockResolvedValue(undefined);

    const error = await harness.controller
      .logout()
      .catch((reason: unknown) => reason);

    expect((error as Error).message).toContain('设备推送注销失败');
    expect((error as Error).message).not.toContain('native-push-token');
    expect(harness.api.logout).toHaveBeenCalledTimes(1);
    expect(harness.controller.authenticated).toBe(false);
    expect(harness.runtime.sse.stopListening).toHaveBeenCalledTimes(1);
    expect(harness.router.replace).toHaveBeenCalledWith({ name: 'login' });
  });

  it('退出时先完成设备推送注销，再撤销服务端与本地会话', async () => {
    const harness = createHarness();
    const order: string[] = [];
    harness.runtime.session.setAccessToken('access-token');
    vi.mocked(harness.api.logout).mockImplementation(async () => {
      order.push('server');
    });
    const withCleanup = createSessionController({
      api: harness.api,
      beforeLogout: async () => {
        expect(withCleanup.authenticated).toBe(true);
        order.push('push');
      },
      eventBus: harness.eventBus,
      namespace: 'test-app',
      pinia: harness.pinia,
      router: harness.router,
      runtime: harness.runtime,
      storage: harness.storage,
    });
    vi.spyOn(harness.runtime.session, 'clear').mockImplementation(() => {
      order.push('local');
      harness.accessToken.value = null;
    });

    await withCleanup.logout();

    expect(order).toEqual(['push', 'server', 'local']);
    expect(withCleanup.authenticated).toBe(false);
    expect(harness.router.replace).toHaveBeenCalledWith({ name: 'login' });
  });

  it('超管持有通配权限码时 hasPermission 恒为真', async () => {
    const harness = createHarness();
    harness.runtime.session.setAccessToken('access-token');
    vi.mocked(harness.api.getInfo).mockResolvedValue({
      ...userInfo,
      permissions: ['*:*:*'],
      roles: ['superadmin'],
    });

    await harness.controller.bootstrap();

    expect(harness.controller.hasPermission('workflow:definition:edit')).toBe(
      true,
    );
    expect(harness.controller.hasPermission('system:user:remove')).toBe(true);
  });

  it('普通用户按本端权限码逐项判断', async () => {
    const harness = createHarness();
    harness.runtime.session.setAccessToken('access-token');
    vi.mocked(harness.api.getInfo).mockResolvedValue(userInfo);

    await harness.controller.bootstrap();

    expect(harness.controller.hasPermission('workflow:task:edit')).toBe(true);
    expect(harness.controller.hasPermission('system:user:list')).toBe(false);
  });

  it('并发续期只轮换一次 refresh_token，多路调用共享同一结果', async () => {
    const harness = createHarness();
    harness.storage.setItem('refresh-token', 'rt-1');
    harness.storage.setItem('refresh-expire-in', String(Date.now() + 60_000));
    let resolveRefresh!: (value: LoginResult) => void;
    const refresh = vi.fn(
      () =>
        new Promise<LoginResult>((resolve) => {
          resolveRefresh = resolve;
        }),
    );
    vi.mocked(harness.api.refreshToken).mockImplementation(refresh);

    const first = harness.controller.refresh();
    const second = harness.controller.refresh();
    resolveRefresh({
      access_token: 'at-2',
      client_id: 'mud-app-2026',
      expire_in: 3600,
      refresh_expire_in: 7200,
      refresh_token: 'rt-2',
    });

    await expect(first).resolves.toBe(true);
    await expect(second).resolves.toBe(true);
    expect(refresh).toHaveBeenCalledTimes(1);
    expect(refresh).toHaveBeenCalledWith('rt-1');
    expect(harness.accessToken.value).toBe('at-2');
    expect(harness.storage.getItem('refresh-token')).toBe('rt-2');
  });

  it('刷新令牌已过期时短路续期，不再发起必然失败的请求', async () => {
    const harness = createHarness();
    harness.storage.setItem('refresh-token', 'rt-1');
    harness.storage.setItem('refresh-expire-in', String(Date.now() - 60_000));

    await expect(harness.controller.refresh()).resolves.toBe(false);
    expect(harness.api.refreshToken).not.toHaveBeenCalled();
  });

  it('续期在途期间完成登出，迟到响应不得回写令牌复活会话', async () => {
    const harness = createHarness();
    harness.storage.setItem('refresh-token', 'rt-1');
    harness.storage.setItem('refresh-expire-in', String(Date.now() + 60_000));
    let resolveRefresh!: (value: LoginResult) => void;
    vi.mocked(harness.api.refreshToken).mockImplementation(
      () =>
        new Promise<LoginResult>((resolve) => {
          resolveRefresh = resolve;
        }),
    );
    vi.mocked(harness.api.logout).mockResolvedValue(undefined);

    const pending = harness.controller.refresh();
    await harness.controller.logout();
    resolveRefresh({
      access_token: 'at-late',
      client_id: 'mud-app-2026',
      expire_in: 3600,
      refresh_expire_in: 7200,
      refresh_token: 'rt-late',
    });

    await expect(pending).resolves.toBe(false);
    expect(harness.accessToken.value).toBeNull();
    expect(harness.storage.getItem('refresh-token')).toBeNull();
    expect(harness.controller.authenticated).toBe(false);
  });

  it('启动拉取用户信息遇到 401 时清理会话并标记登录过期', async () => {
    const harness = createHarness();
    harness.runtime.session.setAccessToken('access-token');
    vi.mocked(harness.api.getInfo).mockRejectedValue(
      new UnauthorizedException('登录状态已失效'),
    );

    await expect(harness.controller.bootstrap()).rejects.toThrow(
      '登录状态已失效',
    );

    expect(harness.controller.authenticated).toBe(false);
    expect(harness.controller.loginExpired).toBe(true);
    expect(harness.controller.refreshToken).toBeNull();
  });

  it('启动拉取用户信息网络失败时保留会话并允许后续重试', async () => {
    const harness = createHarness();
    harness.runtime.session.setAccessToken('access-token');
    vi.mocked(harness.api.getInfo).mockRejectedValue(new Error('网络不可用'));

    await expect(harness.controller.bootstrap()).rejects.toThrow('网络不可用');

    expect(harness.controller.authenticated).toBe(true);
    expect(harness.controller.ready).toBe(true);
  });
});
