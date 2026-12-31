import type { RouteRecordRaw } from 'vue-router';

import { createMemoryHistory, createRouter } from 'vue-router';

import { UnauthorizedException } from '@mud/contracts/http';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { resetStaticRoutes } from '../utils/helpers/reset-routes';
import { createRouterGuard, invalidateInstallStatusCache } from './guard';

const state = vi.hoisted(() => ({
  accessToken: null as null | string,
  accessRoutes: [] as RouteRecordRaw[],
  isAccessChecked: false,
  installStatus: null as null | { status: string },
  setAccessMenus: vi.fn(),
  setAccessRoutes: vi.fn(),
  setIsAccessChecked: vi.fn(),
  userInfo: null as null | { homePath: string },
  fetchUserInfo: vi.fn(),
  generateAccess: vi.fn(),
}));

vi.mock('@/api/install', () => ({
  getInstallStatusApi: vi.fn(async () => state.installStatus),
}));
vi.mock('@/core/preferences', () => ({
  preferences: {
    app: { defaultHomePath: '/dashboard' },
    transition: { progress: false },
  },
}));
vi.mock('@/router/routes', () => ({
  accessRoutes: [],
  coreRouteNames: [
    'Root',
    'Login',
    'Forbidden',
    'InternalError',
    'FallbackNotFound',
  ],
}));
vi.mock('@/runtime', () => ({ runtime: { clientId: 'test-client' } }));
vi.mock('@/stores', () => ({
  useAccessStore: () => ({
    get accessToken() {
      return state.accessToken;
    },
    get accessRoutes() {
      return state.accessRoutes;
    },
    get isAccessChecked() {
      return state.isAccessChecked;
    },
    setAccessMenus: state.setAccessMenus,
    setAccessRoutes: (routes: RouteRecordRaw[]) => {
      state.accessRoutes = routes;
    },
    setAccessToken: (token: null | string) => {
      state.accessToken = token;
    },
    setIsAccessChecked: (checked: boolean) => {
      state.isAccessChecked = checked;
    },
  }),
  useAuthStore: () => ({ fetchUserInfo: state.fetchUserInfo }),
  useUserStore: () => ({
    get userInfo() {
      return state.userInfo;
    },
  }),
}));
vi.mock('@/utils', () => ({ startProgress: vi.fn(), stopProgress: vi.fn() }));
vi.mock('./access', () => ({ generateAccess: state.generateAccess }));

const component = { render: () => null };
const coreRoutes: RouteRecordRaw[] = [
  { name: 'Root', path: '/', component },
  { name: 'Login', path: '/auth/login', component },
  { name: 'Install', path: '/install', component },
  { name: 'Forbidden', path: '/403', component },
  { name: 'InternalError', path: '/500', component },
  { name: 'FallbackNotFound', path: '/:path(.*)*', component },
];
const highRoutes: RouteRecordRaw[] = [
  {
    name: 'HighOnly',
    path: '/high',
    redirect: '/high/child',
    children: [{ name: 'HighChild', path: '/high/child', component }],
  },
];
const lowRoutes: RouteRecordRaw[] = [
  {
    name: 'LowOnly',
    path: '/low',
    redirect: '/low/child',
    children: [{ name: 'LowChild', path: '/low/child', component }],
  },
];

function setupRouter() {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      ...coreRoutes,
      { name: 'Dashboard', path: '/dashboard', component },
    ],
  });
  createRouterGuard(router);
  return router;
}

describe('账号切换后的路由访问守卫', () => {
  let router: ReturnType<typeof setupRouter>;
  let currentRoutes: RouteRecordRaw[];

  beforeEach(() => {
    router = setupRouter();
    currentRoutes = [];
    state.accessToken = null;
    state.accessRoutes = [];
    state.isAccessChecked = false;
    state.userInfo = null;
    state.installStatus = null;
    invalidateInstallStatusCache();
    state.fetchUserInfo.mockReset();
    state.generateAccess.mockReset();
    state.generateAccess.mockImplementation(async () => {
      currentRoutes.forEach((route) => router.addRoute('Root', route));
      return { accessibleMenus: [], accessibleRoutes: currentRoutes };
    });
  });

  async function login(
    token: string,
    routes: RouteRecordRaw[],
    homePath: string,
  ) {
    currentRoutes = routes;
    state.accessToken = token;
    state.isAccessChecked = false;
    state.userInfo = { homePath };
    await router.push('/dashboard');
  }

  function logout() {
    resetStaticRoutes(router, coreRoutes);
    state.accessToken = null;
    state.accessRoutes = [];
    state.isAccessChecked = false;
    state.userInfo = null;
  }

  it('高权限登出后，低权限直接访问旧地址进入 403，移除残留路由后进入 404', async () => {
    await login('high-token', highRoutes, '/high/child');
    expect(router.currentRoute.value.name).toBe('HighChild');

    logout();
    await login('low-token', lowRoutes, '/low/child');
    expect(router.currentRoute.value.name).toBe('LowChild');

    // 即使因异常残留旧账号路由，守卫也必须按低权限授权集合拦截。
    const staleHighRoute = highRoutes.find(
      (route) => route.name === 'HighOnly',
    );
    if (!staleHighRoute) {
      throw new Error('测试高权限路由不存在');
    }
    router.addRoute('Root', staleHighRoute);
    await router.push('/high/child');
    expect(router.currentRoute.value.name).toBe('Forbidden');

    router.removeRoute('HighChild');
    router.removeRoute('HighOnly');
    await router.push('/high/child');
    expect(router.currentRoute.value.name).toBe('FallbackNotFound');

    await router.push('/low/child');
    expect(router.currentRoute.value.name).toBe('LowChild');
  });

  it('未登录访问尚未注册的地址时进入登录页而不是停在 404', async () => {
    // 会话超时/登出后 token 为空、动态路由已移除，刷新旧地址会被 404 兜底匹配；
    // 此时必须继续走鉴权回到登录页（历史缺陷：直接放行 404 且无法自救）。
    state.accessToken = null;
    state.isAccessChecked = false;

    await router.push('/analytics');

    expect(router.currentRoute.value.name).toBe('Login');
    expect(router.currentRoute.value.query.redirect).toBe('%2Fanalytics');
  });

  it('会话真的失效时清理本端令牌并回登录页', async () => {
    state.accessToken = 'stale-token';
    state.isAccessChecked = false;
    state.userInfo = null;
    state.fetchUserInfo.mockRejectedValue(new UnauthorizedException('未登录'));

    await router.push('/analytics');

    expect(router.currentRoute.value.name).toBe('Login');
    expect(state.accessToken).toBeNull();
    expect(state.isAccessChecked).toBe(false);
    expect(state.accessRoutes).toEqual([]);
  });

  it('网络/服务端故障时保留令牌，落到可重试的错误页', async () => {
    // 历史缺陷：任何失败都当会话失效并删令牌，开发期改一次页面（后端重启/代理抖动）就被登出。
    state.accessToken = 'valid-token';
    state.isAccessChecked = false;
    state.userInfo = null;
    state.fetchUserInfo.mockRejectedValue(new Error('Network Error'));

    await router.push('/analytics');

    expect(router.currentRoute.value.name).toBe('InternalError');
    expect(router.currentRoute.value.query.redirect).toBe('%2Fanalytics');
    expect(state.accessToken).toBe('valid-token');
    expect(state.isAccessChecked).toBe(false);
  });

  it('后端明确未安装时，本地残留令牌不得绕过安装向导门禁', async () => {
    // 历史缺陷：残留令牌让守卫跳过安装门禁，直接去打 getInfo/refresh，后端没库只能回 5xx，
    // 页面永远停在可重试错误页，永远到不了初始化向导。
    state.accessToken = 'stale-token';
    state.isAccessChecked = false;
    state.installStatus = { status: 'notInstalled' };

    await router.push('/analytics');

    expect(router.currentRoute.value.path).toBe('/install');
    expect(state.fetchUserInfo).not.toHaveBeenCalled();
  });

  it('旧运营页地址会重定向到新地址并保留查询参数', async () => {
    await login(
      'token',
      [{ name: 'OpsUsage', path: '/ai-ops/usage', component }],
      '/ai-ops/usage',
    );

    await router.push('/ai/usage?jobId=5001');

    expect(router.currentRoute.value.path).toBe('/ai-ops/usage');
    expect(router.currentRoute.value.query).toEqual({ jobId: '5001' });
  });

  it('登录后回跳目标已不可达时回首页而不是 404', async () => {
    await router.push({
      path: '/auth/login',
      query: { redirect: '/gone/page' },
    });
    expect(router.currentRoute.value.name).toBe('Login');

    // 模拟重新登录：token 恢复、路由需重新生成，from.query.redirect 仍指向已下线的页面
    currentRoutes = lowRoutes;
    state.accessToken = 'new-token';
    state.isAccessChecked = false;
    state.userInfo = { homePath: '/low/child' };

    await router.push('/dashboard');

    expect(router.currentRoute.value.name).toBe('LowChild');
  });
});
