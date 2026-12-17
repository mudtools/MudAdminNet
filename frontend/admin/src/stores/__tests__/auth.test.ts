import { UnauthorizedException } from '@mud/contracts/http';
import { cacheItems, clearSelectorCache, readCachedItem } from '@mud/selectors';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAuthStore } from '../auth';

const mocks = vi.hoisted(() => ({
  accessStore: {
    applyLoginResult: vi.fn(),
    loginExpired: false,
    setAccessCodes: vi.fn(),
    setAccessToken: vi.fn(),
    setLoginExpired: vi.fn(),
  },
  doLogout: vi.fn(),
  getUserInfoApi: vi.fn(),
  loadingStore: { globalLoading: false },
  loginApi: vi.fn(),
  notificationError: vi.fn(),
  notificationSuccess: vi.fn(),
  notificationWarning: vi.fn(),
  push: vi.fn(),
  replace: vi.fn(),
  resetAllStores: vi.fn(),
  resetCache: vi.fn(),
  stopListening: vi.fn(),
  userStore: { setUserInfo: vi.fn() },
}));

vi.mock('@/api', () => ({
  doLogout: mocks.doLogout,
  getUserInfoApi: mocks.getUserInfoApi,
  loginApi: mocks.loginApi,
}));

vi.mock('@/core/preferences', () => ({
  preferences: { app: { defaultHomePath: '/dashboard' } },
}));

vi.mock('@/locales', () => ({
  $t: (key: string) => key,
}));

vi.mock('@/runtime', () => ({
  runtime: {
    clientId: 'mud-admin-2026',
    sse: { stopListening: mocks.stopListening },
  },
}));

vi.mock('@/stores/modules', () => ({
  useAccessStore: () => mocks.accessStore,
  useUserStore: () => mocks.userStore,
}));

vi.mock('../dict', () => ({
  useDictStore: () => ({ resetCache: mocks.resetCache }),
}));

vi.mock('../loading', () => ({
  useGlobalLoadingStore: () => mocks.loadingStore,
}));

vi.mock('../setup', () => ({
  resetAllStores: mocks.resetAllStores,
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({
    currentRoute: { value: { fullPath: '/messages' } },
    push: mocks.push,
    replace: mocks.replace,
  }),
}));

const loginParams = {
  grantType: 'password' as const,
  password: 'secret',
  username: 'admin',
};

describe('管理端认证会话', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    clearSelectorCache();
    setActivePinia(createPinia());
    mocks.accessStore.loginExpired = false;
    mocks.loadingStore.globalLoading = false;
    mocks.loginApi.mockResolvedValue({
      access_token: 'admin-token',
      client_id: 'mud-admin-2026',
    });
    mocks.getUserInfoApi.mockResolvedValue({
      permissions: ['system:user:list'],
      roles: ['admin'],
      user: { nickName: '管理员', userId: '1', userName: 'admin' },
    });
    mocks.doLogout.mockResolvedValue(undefined);
    mocks.push.mockResolvedValue(undefined);
    mocks.replace.mockResolvedValue(undefined);
    window.notification = {
      error: mocks.notificationError,
      success: mocks.notificationSuccess,
      warning: mocks.notificationWarning,
    } as unknown as typeof window.notification;
  });

  it('登录初始化失败撤销半登录会话；撤销 401 不额外告警', async () => {
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => {});
    mocks.getUserInfoApi.mockRejectedValue(new Error('读取用户信息失败'));
    mocks.doLogout.mockRejectedValue(new UnauthorizedException('会话已不存在'));

    await expect(useAuthStore().authLogin(loginParams)).rejects.toThrow(
      '读取用户信息失败',
    );

    expect(mocks.accessStore.applyLoginResult).toHaveBeenCalledWith(
      expect.objectContaining({ access_token: 'admin-token' }),
    );
    expect(mocks.doLogout).toHaveBeenCalledOnce();
    expect(mocks.stopListening).toHaveBeenCalledOnce();
    expect(mocks.resetAllStores).toHaveBeenCalledOnce();
    expect(mocks.push).not.toHaveBeenCalled();
    expect(mocks.replace).not.toHaveBeenCalled();
    expect(mocks.notificationWarning).not.toHaveBeenCalled();
    consoleError.mockRestore();
  });

  it('初始化撤销网络失败仍清本地并给出不含令牌的可操作提示', async () => {
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => {});
    mocks.getUserInfoApi.mockRejectedValue(new Error('初始化失败'));
    mocks.doLogout.mockRejectedValue(new Error('network admin-token'));

    await expect(useAuthStore().authLogin(loginParams)).rejects.toThrow(
      '初始化失败',
    );

    expect(mocks.resetAllStores).toHaveBeenCalledOnce();
    expect(mocks.notificationWarning).toHaveBeenCalledWith(
      expect.objectContaining({
        description: expect.stringContaining('服务端会话撤销失败'),
      }),
    );
    expect(
      mocks.notificationWarning.mock.calls[0]?.[0].description,
    ).not.toContain('admin-token');
    consoleError.mockRestore();
  });

  it('退出 401 按已登出清理并跳转，不弹撤销失败', async () => {
    mocks.doLogout.mockRejectedValue(new UnauthorizedException('会话已不存在'));

    await expect(useAuthStore().logout(false)).resolves.toBeUndefined();

    expect(mocks.stopListening).toHaveBeenCalledOnce();
    expect(mocks.resetAllStores).toHaveBeenCalledOnce();
    expect(mocks.notificationError).not.toHaveBeenCalled();
    expect(mocks.replace).toHaveBeenCalledWith({
      path: '/auth/login',
      query: {},
    });
  });

  it('退出网络故障仍清理并保留可操作提示与目标路由', async () => {
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => {});
    mocks.doLogout.mockRejectedValue(new Error('network admin-token'));

    await expect(useAuthStore().logout()).resolves.toBeUndefined();

    expect(mocks.resetAllStores).toHaveBeenCalledOnce();
    expect(mocks.replace).toHaveBeenCalledWith({
      path: '/auth/login',
      query: { redirect: '%2Fmessages' },
    });
    expect(mocks.notificationError).toHaveBeenCalledWith(
      expect.objectContaining({
        description: expect.stringContaining('服务端会话撤销失败'),
      }),
    );
    expect(
      mocks.notificationError.mock.calls[0]?.[0].description,
    ).not.toContain('admin-token');
    consoleError.mockRestore();
  });

  it('初始化完成后的页面跳转失败不得撤销已登录会话', async () => {
    mocks.push.mockRejectedValue(new Error('navigation'));

    await expect(useAuthStore().authLogin(loginParams)).rejects.toThrow(
      'navigation',
    );

    expect(mocks.doLogout).not.toHaveBeenCalled();
    expect(mocks.resetAllStores).not.toHaveBeenCalled();
  });

  it('刷新用户信息时同步清理选择器会话缓存', async () => {
    cacheItems('admin-user', [{ key: '1', label: '上一个账号' }]);

    await useAuthStore().fetchUserInfo();

    expect(readCachedItem('admin-user', '1')).toBeUndefined();
    expect(mocks.resetCache).toHaveBeenCalledOnce();
  });
});
