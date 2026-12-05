import type { NetworkMonitor } from '@/composables/network';
import type { SessionController } from '@/session/controller';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { eventBusKey, networkKey, sessionKey } from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import ErrorView from '@/views/errors/ErrorView.vue';
import OfflineView from '@/views/errors/OfflineView.vue';
import SessionExpiredView from '@/views/errors/SessionExpiredView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mounted: ReturnType<typeof createApp>[] = [];
const events = createAppEventBus();
const clearSession = vi.fn();
let online = true;
let authenticated = true;

const network = {
  get online() {
    return online;
  },
  source: 'h5',
  start: async () => undefined,
  stop: async () => undefined,
} satisfies NetworkMonitor;

const session = {
  get authenticated() {
    return authenticated;
  },
  clearSession,
} as unknown as SessionController;

function createTestRouter() {
  const stub = { render: () => null };
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: stub },
      { path: '/login', name: 'login', component: stub },
      { path: '/offline', name: 'offline', component: stub },
      { path: '/session-expired', name: 'session-expired', component: stub },
      { path: '/error', name: 'error', component: stub },
      { path: '/403', name: 'forbidden', component: stub },
      { path: '/404', name: 'page-not-found', component: stub },
      { path: '/tasks/:kind(wait|copy|done)', name: 'tasks', component: stub },
    ],
  });
}

async function mount(
  component: Parameters<typeof createApp>[0],
  path: string,
  props?: Record<string, unknown>,
) {
  const router = createTestRouter();
  await router.push(path);
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(component, props);
  app.use(router);
  app.provide(eventBusKey, events);
  app.provide(networkKey, network);
  app.provide(sessionKey, session);
  app.mount(root);
  mounted.push(app);
  return { root, router };
}

async function flush() {
  for (let index = 0; index < 4; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await nextTick();
  }
}

function retry(root: HTMLElement) {
  const button = root.querySelector('.mud-error-state__retry');
  if (!button) throw new Error('未找到重试按钮');
  button.dispatchEvent(new MouseEvent('click', { bubbles: true }));
}

beforeEach(() => {
  online = true;
  authenticated = true;
  clearSession.mockReset();
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端错误页', () => {
  it('404 页展示页面不存在文案，重试回到首页', async () => {
    const { root, router } = await mount(ErrorView, '/404', { code: '404' });
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '页面不存在',
    );
    expect(root.querySelector('.mud-error-state__message')?.textContent).toBe(
      '页面地址可能已变更或已被移除。',
    );
    expect(
      root.querySelector('.mud-error-state__retry')?.textContent?.trim(),
    ).toBe('返回首页');

    retry(root);
    await flush();
    expect(router.currentRoute.value.name).toBe('home');
  });

  it('403 页在已登录时不展示重新登录入口，重试回到首页', async () => {
    const { root, router } = await mount(ErrorView, '/403', { code: '403' });
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '无访问权限',
    );
    expect(root.querySelector('.center-page__extra')).toBeNull();

    retry(root);
    await flush();
    expect(router.currentRoute.value.name).toBe('home');
  });

  it('403 页在未登录时额外提供重新登录入口', async () => {
    authenticated = false;
    const { root, router } = await mount(ErrorView, '/403', { code: '403' });
    await flush();

    const extra = root.querySelector('.center-page__extra');
    expect(extra).not.toBeNull();
    (extra?.querySelector('button') as HTMLElement).dispatchEvent(
      new MouseEvent('click', { bubbles: true }),
    );
    await flush();

    expect(router.currentRoute.value.name).toBe('login');
  });

  it('通用错误页透出服务端文案，重试回到 redirect 指向的已注册页面', async () => {
    const { root, router } = await mount(
      ErrorView,
      '/error?message=接口异常&redirect=%2Ftasks%2Fwait',
      { code: 'error' },
    );
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '页面加载失败',
    );
    expect(root.querySelector('.mud-error-state__message')?.textContent).toBe(
      '接口异常',
    );
    expect(
      root.querySelector('.mud-error-state__retry')?.textContent?.trim(),
    ).toBe('重新加载');

    retry(root);
    await flush();
    expect(router.currentRoute.value.name).toBe('tasks');
    expect(router.currentRoute.value.params.kind).toBe('wait');
  });

  it('通用错误页的 redirect 指向登录页时回落首页，避免来回打转', async () => {
    const { root, router } = await mount(
      ErrorView,
      '/error?redirect=%2Flogin',
      { code: 'error' },
    );
    await flush();

    retry(root);
    await flush();
    expect(router.currentRoute.value.name).toBe('home');
  });

  it('通用错误页在断网时把用户送到离线页', async () => {
    online = false;
    const { root, router } = await mount(
      ErrorView,
      '/error?redirect=%2Ftasks%2Fwait',
      { code: 'error' },
    );
    await flush();

    retry(root);
    await flush();
    expect(router.currentRoute.value.name).toBe('offline');
  });

  it('会话过期页先清理会话再跳登录，并带上过期提示与回跳地址', async () => {
    const { root, router } = await mount(
      SessionExpiredView,
      '/session-expired?redirect=%2Ftasks%2Fwait',
    );
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '登录状态已过期',
    );
    expect(root.querySelector('.mud-error-state__message')?.textContent).toBe(
      '为保护账号安全，移动端会话已失效。重新登录后将返回原页面。',
    );

    retry(root);
    await flush();

    expect(clearSession).toHaveBeenCalledWith('logout');
    expect(router.currentRoute.value.name).toBe('login');
    expect(router.currentRoute.value.query.notice).toBe('expired');
    expect(router.currentRoute.value.query.redirect).toBe('/tasks/wait');
  });

  it('离线页仍断网时留在本页，恢复连接后重试回到原页面', async () => {
    online = false;
    const { root, router } = await mount(
      OfflineView,
      '/offline?redirect=%2Ftasks%2Fwait',
    );
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '网络连接已断开',
    );
    expect(root.querySelector('.mud-error-state__message')?.textContent).toBe(
      '应用会持续监听网络状态，恢复连接后点击重试即可回到原页面。',
    );
    expect(
      root.querySelector('.mud-error-state__retry')?.textContent?.trim(),
    ).toBe('重试');

    retry(root);
    await flush();
    expect(router.currentRoute.value.name).toBe('offline');

    online = true;
    retry(root);
    await flush();
    expect(router.currentRoute.value.name).toBe('tasks');
  });
});
