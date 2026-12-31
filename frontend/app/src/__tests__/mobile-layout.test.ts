import type { MobileApi } from '@/api/client';
import type { NetworkMonitor } from '@/composables/network';
import type { SessionController } from '@/session/controller';
import type { ApplicationRuntime } from '@mud/core';

import { createApp, defineComponent, h, nextTick } from 'vue';
import { createMemoryHistory, createRouter, RouterView } from 'vue-router';

import MobileLayout from '@/layouts/MobileLayout.vue';
import { router as appRouter } from '@/router';
import {
  eventBusKey,
  mobileApiKey,
  networkKey,
  runtimeKey,
  sessionKey,
} from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import { brandSettings } from '@mud/core/branding';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const unreadMessages = vi.fn();
const tasks = vi.fn();
const httpGet = vi.fn();
const mounted: ReturnType<typeof createApp>[] = [];
const events = createAppEventBus();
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

const api = { tasks, unreadMessages } as unknown as MobileApi;

const session = {
  get authenticated() {
    return authenticated;
  },
} as unknown as SessionController;

const runtime = {
  http: { get: httpGet },
  session: { namespace: 'mobile-layout-test' },
} as unknown as ApplicationRuntime;

function createTestRouter() {
  const stub = { render: () => null };
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        path: '/',
        component: MobileLayout,
        children: [
          {
            path: '',
            name: 'home',
            component: stub,
            meta: { title: '工作台' },
          },
          {
            path: 'tasks/:kind(wait|copy|done)',
            name: 'tasks',
            component: stub,
            meta: { title: '任务' },
          },
          {
            path: 'tasks/:kind(wait|copy|done)/:taskId',
            name: 'task-detail',
            component: stub,
            meta: { hideTabbar: true, title: '任务详情' },
          },
          {
            path: 'messages',
            name: 'messages',
            component: stub,
            meta: { title: '消息' },
          },
          {
            path: 'profile',
            name: 'profile',
            component: stub,
            meta: { title: '我的' },
          },
        ],
      },
    ],
  });
}

async function mountLayout(path: string) {
  const router = createTestRouter();
  await router.push(path);
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  // 外层只渲染 RouterView，由路由树里的 MobileLayout 作为布局组件挂载一次
  const shell = defineComponent({ render: () => h(RouterView) });
  const app = createApp(shell);
  app.use(router);
  app.provide(eventBusKey, events);
  app.provide(mobileApiKey, api);
  app.provide(networkKey, network);
  app.provide(runtimeKey, runtime);
  app.provide(sessionKey, session);
  app.mount(root);
  mounted.push(app);
  return { root, router };
}

async function flush() {
  for (let index = 0; index < 3; index += 1) {
    await vi.advanceTimersByTimeAsync(100);
    await nextTick();
  }
}

function tab(root: HTMLElement, title: string) {
  const item = [...root.querySelectorAll('.van-tabbar-item')].find(
    (element) =>
      element.querySelector('.van-tabbar-item__text')?.textContent?.trim() ===
      title,
  );
  if (!item) throw new Error(`未找到底部导航项：${title}`);
  return item as HTMLElement;
}

function badgeText(item: HTMLElement) {
  return item.querySelector('.van-badge')?.textContent?.trim() ?? '';
}

beforeEach(() => {
  vi.useFakeTimers();
  online = true;
  authenticated = true;
  unreadMessages.mockReset();
  unreadMessages.mockResolvedValue(3);
  tasks.mockReset();
  tasks.mockResolvedValue({ rows: [], total: 5 });
  httpGet.mockReset();
  httpGet.mockResolvedValue(null);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
  brandSettings.name = 'MudAdmin.net';
  brandSettings.platform = '';
  vi.useRealTimers();
});

describe('移动端外壳布局', () => {
  it('底部角标来自 useTabbarBadges：待办数与未读消息数分别落到任务与消息项', async () => {
    const { root } = await mountLayout('/');
    await flush();

    expect(unreadMessages).toHaveBeenCalledTimes(1);
    expect(tasks).toHaveBeenCalledWith('wait', { pageNum: 1, pageSize: 1 });
    expect(badgeText(tab(root, '任务'))).toBe('5');
    expect(badgeText(tab(root, '消息'))).toBe('3');
    expect(badgeText(tab(root, '首页'))).toBe('');
    expect(badgeText(tab(root, '我的'))).toBe('');
  });

  it('消息变更事件会重算角标', async () => {
    const { root } = await mountLayout('/');
    await flush();
    expect(badgeText(tab(root, '消息'))).toBe('3');

    unreadMessages.mockResolvedValue(1);
    tasks.mockResolvedValue({ rows: [], total: 2 });
    events.emit('messages:changed', undefined);
    await flush();

    expect(unreadMessages).toHaveBeenCalledTimes(2);
    expect(badgeText(tab(root, '消息'))).toBe('1');
    expect(badgeText(tab(root, '任务'))).toBe('2');
  });

  it('未登录时不拉取角标', async () => {
    authenticated = false;
    const { root } = await mountLayout('/');
    await flush();

    expect(unreadMessages).not.toHaveBeenCalled();
    expect(tasks).not.toHaveBeenCalled();
    expect(badgeText(tab(root, '任务'))).toBe('');
    expect(badgeText(tab(root, '消息'))).toBe('');
  });

  it('离线时不拉取角标', async () => {
    online = false;
    const { root } = await mountLayout('/');
    await flush();

    expect(unreadMessages).not.toHaveBeenCalled();
    expect(tasks).not.toHaveBeenCalled();
    expect(badgeText(tab(root, '任务'))).toBe('');
  });

  it('会话失效后角标清零', async () => {
    const { root } = await mountLayout('/');
    await flush();
    expect(badgeText(tab(root, '任务'))).toBe('5');

    events.emit('session:changed', false);
    await flush();

    expect(badgeText(tab(root, '任务'))).toBe('');
    expect(badgeText(tab(root, '消息'))).toBe('');
  });

  it('route.meta.hideTabbar 为真时隐藏 Tabbar 且不预留底部安全区', async () => {
    const { root } = await mountLayout('/tasks/wait/9007199254740993');
    await flush();

    expect(root.querySelector('.van-tabbar')).toBeNull();
    expect(
      root.querySelector('.mobile-content')?.classList.contains('has-tabbar'),
    ).toBe(false);
  });

  it('根页签按路由高亮，三类任务列表都高亮「任务」', async () => {
    for (const path of ['/tasks/wait', '/tasks/copy', '/tasks/done']) {
      const { root } = await mountLayout(path);
      await flush();

      expect(
        tab(root, '任务').classList.contains('van-tabbar-item--active'),
      ).toBe(true);
      expect(
        tab(root, '首页').classList.contains('van-tabbar-item--active'),
      ).toBe(false);
    }
  });

  it('消息与我的页各自高亮对应页签', async () => {
    const messages = await mountLayout('/messages');
    await flush();
    expect(
      tab(messages.root, '消息').classList.contains('van-tabbar-item--active'),
    ).toBe(true);

    const profile = await mountLayout('/profile');
    await flush();
    expect(
      tab(profile.root, '我的').classList.contains('van-tabbar-item--active'),
    ).toBe(true);
  });

  it('二级页面统一隐藏底部导航，Tabbar 只留在四个根页签', () => {
    const visible = appRouter
      .getRoutes()
      .filter(
        (route) => route.name && !route.meta.public && !route.meta.hideTabbar,
      )
      .map((route) => String(route.name))
      .sort();

    expect(visible).toEqual(['home', 'messages', 'profile', 'tasks']);
  });

  it('文档标题随路由标题与品牌名更新', async () => {
    const { root, router } = await mountLayout('/tasks/wait');
    await flush();
    expect(document.title).toBe('任务 - MudAdmin.net APP端');

    await router.push('/profile');
    await flush();
    expect(document.title).toBe('我的 - MudAdmin.net APP端');
    expect(root.querySelector('.mobile-content')).not.toBeNull();
  });

  it('角标刷新并发时旧响应晚到不覆盖新值', async () => {
    let resolveFirst!: (value: number) => void;
    unreadMessages
      .mockImplementationOnce(
        () =>
          new Promise<number>((resolve) => {
            resolveFirst = resolve;
          }),
      )
      .mockResolvedValueOnce(8);
    const { root } = await mountLayout('/');
    events.emit('messages:changed', undefined);
    await flush();
    expect(badgeText(tab(root, '消息'))).toBe('8');

    resolveFirst(99);
    await flush();
    expect(badgeText(tab(root, '消息'))).toBe('8');
  });

  it('登出后重新登录会重拉品牌参数，不沿用上一账号品牌', async () => {
    httpGet.mockImplementation(async (url: string) => {
      if (url.includes('sys.brand.name')) return 'Acme';
      if (url.includes('sys.brand.platform')) return '运营平台';
      return null;
    });
    const { root } = await mountLayout('/');
    await flush();
    expect(httpGet).toHaveBeenCalledTimes(2);

    events.emit('session:changed', false);
    events.emit('session:changed', true);
    await flush();

    expect(httpGet).toHaveBeenCalledTimes(4);
    expect(document.title).toContain('Acme 运营平台');
    expect(root).toBeTruthy();
  });
});
