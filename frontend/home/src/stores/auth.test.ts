import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAuthStore } from './auth';

const mocks = vi.hoisted(() => ({
  accessStore: {
    applyLoginResult: vi.fn(),
    setAccessCodes: vi.fn(),
    setAccessToken: vi.fn(),
  },
  currentRoute: {
    value: { fullPath: '/messages', query: {} as Record<string, unknown> },
  },
  exchangeEntryTicket: vi.fn(),
  getUserInfo: vi.fn(),
  logout: vi.fn(),
  messageError: vi.fn(),
  push: vi.fn(),
  replace: vi.fn(),
  resetAllStores: vi.fn(),
  resetRoutes: vi.fn(),
  stopListening: vi.fn(),
  userStore: {
    setUserInfo: vi.fn(),
  },
}));

vi.mock('@/api', () => ({
  exchangeEntryTicket: mocks.exchangeEntryTicket,
  getUserInfo: mocks.getUserInfo,
  login: vi.fn(),
  logout: mocks.logout,
}));

vi.mock('@/core/preferences', () => ({
  preferences: { app: { defaultHomePath: '/dashboard' } },
}));

vi.mock('@/router/access', () => ({
  removeGeneratedRoutes: mocks.resetRoutes,
}));

vi.mock('@/runtime', () => ({
  runtime: {
    clientId: 'mud-biz-2026',
    sse: { stopListening: mocks.stopListening },
  },
}));

vi.mock('@/stores/modules', () => ({
  useAccessStore: () => mocks.accessStore,
}));

vi.mock('@mud/stores', () => ({
  useUserStore: () => mocks.userStore,
}));

vi.mock('antdv-next', () => ({
  message: { error: mocks.messageError },
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({
    currentRoute: mocks.currentRoute,
    push: mocks.push,
    replace: mocks.replace,
  }),
}));

vi.mock('./setup', () => ({
  resetAllStores: mocks.resetAllStores,
}));

describe('业务端认证会话', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    setActivePinia(createPinia());
    mocks.currentRoute.value = {
      fullPath: '/messages',
      query: {},
    };
    mocks.exchangeEntryTicket.mockResolvedValue({
      access_token: 'biz-token',
      client_id: 'mud-biz-2026',
    });
    mocks.logout.mockResolvedValue(undefined);
    mocks.push.mockResolvedValue(undefined);
    mocks.replace.mockResolvedValue(undefined);
  });

  it('接受新账号会话前清理旧账号动态路由', async () => {
    mocks.getUserInfo.mockResolvedValue({
      permissions: [],
      roles: [],
      user: { userId: '1', userName: 'tester' },
    });

    await useAuthStore().exchangeLogin('ticket', 'device');

    expect(mocks.resetRoutes).toHaveBeenCalledOnce();
    expect(mocks.resetRoutes.mock.invocationCallOrder[0]).toBeLessThan(
      mocks.accessStore.applyLoginResult.mock.invocationCallOrder[0] ??
        Number.POSITIVE_INFINITY,
    );
    expect(mocks.push).toHaveBeenCalledWith('/dashboard');
  });

  it('票据兑换后跳转登录前保留的安全内部地址', async () => {
    mocks.currentRoute.value.query = {
      redirect: '/workflow/leave?businessId=leave%3A12',
    };
    mocks.getUserInfo.mockResolvedValue({
      permissions: [],
      roles: [],
      user: { userId: '1', userName: 'tester' },
    });

    await useAuthStore().exchangeLogin('ticket', 'device');

    expect(mocks.push).toHaveBeenCalledWith(
      '/workflow/leave?businessId=leave%3A12',
    );
  });

  it('票据兑换拒绝外部 redirect 并回到默认首页', async () => {
    mocks.currentRoute.value.query = { redirect: 'https://example.com' };
    mocks.getUserInfo.mockResolvedValue({
      permissions: [],
      roles: [],
      user: { userId: '1', userName: 'tester' },
    });

    await useAuthStore().exchangeLogin('ticket', 'device');

    expect(mocks.push).toHaveBeenCalledWith('/dashboard');
  });

  it('票据兑换后用户信息初始化失败应撤销并清理半登录会话', async () => {
    mocks.getUserInfo.mockRejectedValue(new Error('network'));
    mocks.logout.mockRejectedValue(new UnauthorizedException('会话已不存在'));

    await expect(
      useAuthStore().exchangeLogin('ticket', 'device'),
    ).rejects.toMatchObject({
      code: 503,
      message: '登录已完成，但工作台初始化失败，请重新登录。',
    });

    expect(mocks.logout).toHaveBeenCalledOnce();
    expect(mocks.stopListening).toHaveBeenCalledOnce();
    expect(mocks.resetRoutes).toHaveBeenCalledTimes(2);
    expect(mocks.resetAllStores).toHaveBeenCalledOnce();
    expect(mocks.push).not.toHaveBeenCalled();
    expect(mocks.messageError).not.toHaveBeenCalled();
  });

  it('退出接口 401 视为已登出并继续清理与跳转', async () => {
    mocks.logout.mockRejectedValue(new UnauthorizedException('会话已不存在'));

    await expect(useAuthStore().signOut()).resolves.toBe(true);

    expect(mocks.messageError).not.toHaveBeenCalled();
    expect(mocks.resetRoutes).toHaveBeenCalledOnce();
    expect(mocks.resetAllStores).toHaveBeenCalledOnce();
    expect(mocks.replace).toHaveBeenCalledWith({
      path: '/auth/login',
      query: { redirect: '%2Fmessages' },
    });
  });

  it('服务端退出失败时仍清理本地会话并明确提示', async () => {
    mocks.logout.mockRejectedValue(new Error('network'));

    await expect(useAuthStore().signOut()).resolves.toBe(true);

    expect(mocks.messageError).toHaveBeenCalledWith(
      '退出失败，服务端会话尚未撤销，请检查网络后重试。',
    );
    expect(mocks.stopListening).toHaveBeenCalledOnce();
    expect(mocks.resetAllStores).toHaveBeenCalledOnce();
    expect(mocks.replace).toHaveBeenCalledWith({
      path: '/auth/login',
      query: { redirect: '%2Fmessages' },
    });
  });

  it('本地状态清理失败仍应返回登录页', async () => {
    mocks.resetAllStores.mockImplementation(() => {
      throw new Error('store reset failed');
    });
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => {});

    await expect(useAuthStore().signOut()).resolves.toBe(true);

    expect(mocks.resetRoutes).toHaveBeenCalledOnce();
    expect(mocks.replace).toHaveBeenCalledWith({
      path: '/auth/login',
      query: { redirect: '%2Fmessages' },
    });
    consoleError.mockRestore();
  });

  it('服务端退出前先停止监听，避免撤销广播触发二次清理', async () => {
    await expect(useAuthStore().signOut()).resolves.toBe(true);

    expect(mocks.logout).toHaveBeenCalledOnce();
    expect(mocks.stopListening).toHaveBeenCalledOnce();
    expect(mocks.stopListening.mock.invocationCallOrder[0]).toBeLessThan(
      mocks.logout.mock.invocationCallOrder[0] ?? Number.POSITIVE_INFINITY,
    );
    expect(mocks.resetAllStores).toHaveBeenCalledOnce();
    expect(mocks.replace).toHaveBeenCalledWith({
      path: '/auth/login',
      query: { redirect: '%2Fmessages' },
    });
  });

  it('会话失效清理只停听并跳登录，不得再次调用服务端退出', async () => {
    const authStore = useAuthStore();
    await authStore.clearExpiredSession();
    await authStore.clearExpiredSession();

    expect(mocks.logout).not.toHaveBeenCalled();
    expect(mocks.stopListening).toHaveBeenCalledTimes(2);
    expect(mocks.resetRoutes).toHaveBeenCalledTimes(2);
    expect(mocks.resetAllStores).toHaveBeenCalledTimes(2);
    expect(mocks.replace).toHaveBeenCalledWith({ path: '/auth/login' });
  });

  it('auth store 必须提供可用的 $reset，避免退出时中断整轮重置', () => {
    const authStore = useAuthStore();
    expect(() => authStore.$reset()).not.toThrow();
  });

  it('用户信息映射与后台口径一致（avatar / nickName）', async () => {
    mocks.getUserInfo.mockResolvedValue({
      permissions: [],
      roles: [],
      user: {
        avatar: 'oss-100',
        avatarUrl: '/oss/avatar.png',
        nickName: '张三',
        realName: '法定姓名',
        userId: '1',
        userName: 'tester',
      },
    });

    await useAuthStore().exchangeLogin('ticket', 'device');

    expect(mocks.userStore.setUserInfo).toHaveBeenCalledWith(
      expect.objectContaining({
        avatar: 'oss-100',
        avatarUrl: '/oss/avatar.png',
        realName: '张三',
      }),
    );
  });

  it('初始化失败不得把后续跳转失败误报为票据错误', async () => {
    mocks.getUserInfo.mockResolvedValue({
      permissions: [],
      roles: [],
      user: { userId: '1', userName: 'tester' },
    });
    mocks.push.mockRejectedValue(new Error('navigation'));

    const exchange = useAuthStore().exchangeLogin('ticket', 'device');
    await expect(exchange).rejects.toBeInstanceOf(BusinessException);
    await expect(exchange).rejects.toMatchObject({
      code: 502,
    });
    expect(mocks.resetAllStores).not.toHaveBeenCalled();
  });
});
