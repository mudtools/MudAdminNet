import type { NetworkMonitor } from '@/composables/network';
import type { SessionController } from '@/session/controller';

import { defineComponent } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { installRouterGuards } from '@/router/guards';
import { describe, expect, it, vi } from 'vitest';

const view = defineComponent({ render: () => null });

function createGuardedRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: view },
      {
        path: '/login',
        name: 'login',
        component: view,
        meta: { public: true },
      },
      { path: '/403', name: 'forbidden', component: view },
      {
        path: '/documents',
        name: 'documents',
        component: view,
        meta: { permission: 'document:list' },
      },
      {
        path: '/tasks',
        name: 'tasks',
        component: view,
        meta: { title: '待办' },
      },
    ],
  });
}

function createSession(permissions: string[]) {
  return {
    authenticated: true,
    bootstrapped: true,
    loginExpired: false,
    bootstrap: vi.fn(async () => true),
    hasPermission: (code: string) => permissions.includes(code),
  } as unknown as SessionController;
}

const network = { online: true } as NetworkMonitor;

describe('路由守卫权限校验', () => {
  it('无权限码时拦截菜单驱动页面', async () => {
    const router = createGuardedRouter();
    installRouterGuards(router, createSession([]), network);

    await router.push('/documents');
    await router.isReady();

    expect(router.currentRoute.value.name).toBe('forbidden');
  });

  it('持有权限码时放行', async () => {
    const router = createGuardedRouter();
    installRouterGuards(router, createSession(['document:list']), network);

    await router.push('/documents');
    await router.isReady();

    expect(router.currentRoute.value.name).toBe('documents');
  });

  it('未声明 permission 的 Tab 页不被拦截', async () => {
    const router = createGuardedRouter();
    installRouterGuards(router, createSession([]), network);

    await router.push('/tasks');
    await router.isReady();

    expect(router.currentRoute.value.name).toBe('tasks');
  });

  it('公开页不校验权限', async () => {
    const router = createGuardedRouter();
    installRouterGuards(router, createSession([]), network);

    await router.push('/403');
    await router.isReady();

    expect(router.currentRoute.value.name).toBe('forbidden');
  });
});
