import type { RouteRecordRaw } from 'vue-router';

import { createMemoryHistory, createRouter } from 'vue-router';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { UnauthorizedException } from '@mud/contracts/http';

import { createRouterGuard } from './guard';

const mocks = vi.hoisted(() => ({
  accessStore: {
    accessRoutes: [] as RouteRecordRaw[],
    accessToken: 'biz-token',
    isAccessChecked: true,
    setAccessMenus: vi.fn(),
    setAccessRoutes: vi.fn(),
    setIsAccessChecked: vi.fn(),
  },
  authStore: { clearExpiredSession: vi.fn(), fetchUserInfo: vi.fn() },
  generateAccess: vi.fn(),
}));

vi.mock('@/config', () => ({ BIZ_DOMAIN: 'biz' }));
vi.mock('@/core/preferences', () => ({
  preferences: { app: { defaultHomePath: '/dashboard' } },
}));
vi.mock('@/stores', () => ({
  useAccessStore: () => mocks.accessStore,
  useAuthStore: () => mocks.authStore,
}));
vi.mock('./access', () => ({ generateAccess: mocks.generateAccess }));
vi.mock('./routes', () => ({
  accessRoutes: [],
  coreRouteNames: ['Forbidden', 'InternalError', 'Login'],
}));

const component = { render: () => null };

function createTestRouter() {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        component,
        meta: { domain: 'biz' },
        name: 'BizDashboard',
        path: '/dashboard',
      },
      {
        component,
        meta: { businessAppId: '100', domain: 'biz' },
        name: 'BizAppLeave',
        path: '/apps/leave',
      },
      {
        component,
        meta: { domain: 'biz' },
        name: 'BizRestricted',
        path: '/restricted',
      },
      { component, name: 'Forbidden', path: '/403' },
      { component, name: 'InternalError', path: '/500' },
      { component, name: 'Login', path: '/auth/login' },
      {
        component,
        name: 'FallbackNotFound',
        path: '/:path(.*)*',
      },
    ],
  });
  createRouterGuard(router);
  return router;
}

describe('业务端路由守卫', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mocks.accessStore.accessRoutes = [
      {
        component,
        meta: { domain: 'biz' },
        name: 'BizDashboard',
        path: '/dashboard',
      },
    ];
    mocks.accessStore.accessToken = 'biz-token';
    mocks.accessStore.isAccessChecked = true;
    mocks.accessStore.setAccessRoutes.mockImplementation(
      (routes: RouteRecordRaw[]) => {
        mocks.accessStore.accessRoutes = routes;
      },
    );
    mocks.generateAccess.mockResolvedValue({
      accessibleMenus: [],
      accessibleRoutes: mocks.accessStore.accessRoutes,
    });
    // 真实的 clearExpiredSession 会清掉令牌；mock 必须同口径，否则登录页守卫会把人送回原页形成重定向环
    mocks.authStore.clearExpiredSession.mockImplementation(async () => {
      mocks.accessStore.accessToken = '';
    });
  });

  it('已登录访问未知路径时显示 404 而不是 403', async () => {
    const router = createTestRouter();

    await router.push('/missing-page');

    expect(router.currentRoute.value.name).toBe('FallbackNotFound');
  });

  it('未登录访问未知路径时携带原路径进入登录页', async () => {
    mocks.accessStore.accessToken = '';
    const router = createTestRouter();

    await router.push('/missing-page?from=message');

    expect(router.currentRoute.value.name).toBe('Login');
    expect(router.currentRoute.value.query.redirect).toBe(
      '%2Fmissing-page%3Ffrom%3Dmessage',
    );
  });

  it('已登录访问登录页时消费安全的 redirect', async () => {
    const router = createTestRouter();

    await router.push({
      path: '/auth/login',
      query: { redirect: '/workflow/leave?businessId=leave%3A12' },
    });

    expect(router.currentRoute.value.path).toBe('/workflow/leave');
    expect(router.currentRoute.value.name).toBe('FallbackNotFound');
    expect(router.currentRoute.value.query.businessId).toBe('leave:12');
  });

  it('已登录访问登录页时拒绝外部 redirect', async () => {
    const router = createTestRouter();

    await router.push({
      path: '/auth/login',
      query: { redirect: 'https://example.com' },
    });

    expect(router.currentRoute.value.path).toBe('/dashboard');
    expect(router.currentRoute.value.name).toBe('BizDashboard');
  });

  it('拒绝不在当前账号授权集合中的业务路由', async () => {
    const router = createTestRouter();

    await router.push('/restricted');

    expect(router.currentRoute.value.name).toBe('Forbidden');
    expect(mocks.generateAccess).not.toHaveBeenCalled();
  });

  it('进入应用菜单时刷新服务端路由并在下架后拒绝深链', async () => {
    const router = createTestRouter();
    const appRoute: RouteRecordRaw = {
      component,
      meta: { businessAppId: '100', domain: 'biz' },
      name: 'BizAppLeave',
      path: '/apps/leave',
    };
    mocks.generateAccess.mockResolvedValueOnce({
      accessibleMenus: [],
      accessibleRoutes: [appRoute],
    });

    await router.push('/apps/leave');
    expect(router.currentRoute.value.name).toBe('BizAppLeave');

    // 从其它页面（如消息深链）再次进入同一业务应用时必须重新校验菜单是否已下架
    await router.push('/dashboard');
    mocks.generateAccess.mockResolvedValueOnce({
      accessibleMenus: [],
      accessibleRoutes: [],
    });
    await router.push('/apps/leave?from=message');

    expect(mocks.generateAccess).toHaveBeenCalledTimes(2);
    expect(router.currentRoute.value.name).toBe('Forbidden');
  });

  it('会话失效时清会话并回登录页', async () => {
    const router = createTestRouter();
    mocks.accessStore.isAccessChecked = false;
    mocks.accessStore.accessRoutes = [];
    mocks.generateAccess.mockRejectedValueOnce(
      new UnauthorizedException('未登录'),
    );

    await router.push('/dashboard');

    expect(router.currentRoute.value.name).toBe('Login');
    expect(mocks.authStore.clearExpiredSession).toHaveBeenCalledOnce();
  });

  it('网络/服务端故障时保留会话，落到可重试的错误页', async () => {
    // 历史缺陷：任何失败都当会话失效（开发期改一次页面、后端重启一次就掉线）
    const router = createTestRouter();
    mocks.accessStore.isAccessChecked = false;
    mocks.accessStore.accessRoutes = [];
    mocks.generateAccess.mockRejectedValueOnce(new Error('Network Error'));

    await router.push('/dashboard');

    expect(router.currentRoute.value.name).toBe('InternalError');
    expect(mocks.authStore.clearExpiredSession).not.toHaveBeenCalled();
  });

  it('应用路由刷新失败时按拒绝访问处理', async () => {
    const router = createTestRouter();
    mocks.generateAccess.mockRejectedValueOnce(new Error('network'));

    await router.push('/apps/leave');

    expect(router.currentRoute.value.name).toBe('Forbidden');
  });
});
