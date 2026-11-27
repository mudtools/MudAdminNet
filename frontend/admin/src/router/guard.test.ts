import type { RouteRecordRaw } from 'vue-router';

import { createMemoryHistory, createRouter } from 'vue-router';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { resetStaticRoutes } from '../utils/helpers/reset-routes';
import { createRouterGuard } from './guard';

const state = vi.hoisted(() => ({
  accessToken: null as null | string,
  accessRoutes: [] as RouteRecordRaw[],
  isAccessChecked: false,
  setAccessMenus: vi.fn(),
  setAccessRoutes: vi.fn(),
  setIsAccessChecked: vi.fn(),
  userInfo: null as null | { homePath: string },
  fetchUserInfo: vi.fn(),
  generateAccess: vi.fn(),
}));

vi.mock('@/api/install', () => ({ getInstallStatusApi: vi.fn() }));
vi.mock('@/core/preferences', () => ({
  preferences: {
    app: { defaultHomePath: '/dashboard' },
    transition: { progress: false },
  },
}));
vi.mock('@/router/routes', () => ({
  accessRoutes: [],
  coreRouteNames: ['Root', 'Login', 'Forbidden', 'FallbackNotFound'],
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
  { name: 'Forbidden', path: '/403', component },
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
});
