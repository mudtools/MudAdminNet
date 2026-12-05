/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 测试替身集中定义，避免拆出无业务意义的组件文件。 */

import { createApp, defineComponent, h, nextTick } from 'vue';

import HomeView from '@/views/dashboard/HomeView.vue';
import homeSource from '@/views/dashboard/HomeView.vue?raw';
import entriesSource from '@/workspace/entries.ts?raw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => {
  type Handler = (payload: unknown) => void;
  const listeners = new Map<string, Set<Handler>>();
  const emitted: string[] = [];
  return {
    bus: {
      emit(name: string, payload?: unknown) {
        emitted.push(name);
        for (const handler of [...(listeners.get(name) ?? [])]) {
          handler(payload);
        }
      },
      emitted,
      on(name: string, handler: Handler) {
        const set = listeners.get(name) ?? new Set<Handler>();
        listeners.set(name, set);
        set.add(handler);
        return () => {
          set.delete(handler);
        };
      },
      reset() {
        listeners.clear();
        emitted.length = 0;
      },
      size(name: string) {
        return listeners.get(name)?.size ?? 0;
      },
    },
    network: { online: true },
    projectionList: vi.fn(),
    push: vi.fn(),
    routers: vi.fn(),
    session: { userInfo: { deptName: '研发部', realName: '张三' } },
    showToast: vi.fn(),
    tasks: vi.fn(),
    unreadMessages: vi.fn(),
  };
});

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const Slot = defineComponent({
    setup(_, { slots }) {
      return () => h('div', { class: 'stub' }, slots.default?.());
    },
  });
  const Button = defineComponent({
    emits: ['click'],
    setup(_, { emit, slots }) {
      return () =>
        h(
          'button',
          { class: 'stub-button', onClick: () => emit('click') },
          slots.default?.(),
        );
    },
  });
  return {
    Button,
    Cell: Slot,
    CellGroup: Slot,
    Checkbox: Slot,
    Dialog: Slot,
    Empty: Slot,
    Field: Slot,
    Form: Slot,
    Icon: Slot,
    List: Slot,
    Loading: Slot,
    NavBar: Slot,
    Popup: Slot,
    PullRefresh: Slot,
    Sticky: Slot,
    Tab: Slot,
    Tabbar: Slot,
    TabbarItem: Slot,
    Tabs: Slot,
    Tag: Slot,
    showToast: mocks.showToast,
  };
});

vi.mock('@/composables/use-app-name', async () => {
  const { computed } = await import('vue');
  return { useAppName: () => computed(() => 'Mud 移动端') };
});

vi.mock('@/utils/inject', () => ({
  useAppEventBus: () => mocks.bus,
  useMobileApi: () => ({
    routers: mocks.routers,
    tasks: mocks.tasks,
    unreadMessages: mocks.unreadMessages,
  }),
  useNetwork: () => mocks.network,
  useProjection: () => ({ list: mocks.projectionList }),
  useSession: () => mocks.session,
}));

vi.mock('vue-router', () => ({
  useRoute: () => ({ meta: {}, name: 'home' }),
  useRouter: () => ({ back: vi.fn(), push: mocks.push, replace: vi.fn() }),
}));

const RouterLinkStub = defineComponent({
  props: { to: { default: '' } },
  setup(props, { slots }) {
    return () =>
      h(
        'a',
        { class: 'router-link-stub', 'data-to': JSON.stringify(props.to) },
        slots.default?.(),
      );
  },
});

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(HomeView);
  app.component('RouterLink', RouterLinkStub);
  app.mount(root);
  mounted.push(app);
  return root;
}

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
  await nextTick();
}

function statValue(root: HTMLElement, index: number) {
  return root
    .querySelectorAll('.stat')
    [index]?.querySelector('.stat__value')
    ?.textContent?.trim();
}

function menu(component: string, title: string) {
  return { component, meta: { title }, mobile: true, path: `/${component}` };
}

beforeEach(() => {
  vi.resetAllMocks();
  mocks.bus.reset();
  mocks.network.online = true;
  mocks.unreadMessages.mockResolvedValue(0);
  mocks.tasks.mockImplementation(async () => ({ rows: [], total: 0 }));
  mocks.routers.mockResolvedValue([]);
  mocks.projectionList.mockResolvedValue({
    items: [],
    pageNum: 1,
    pageSize: 5,
    total: 0,
  });
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端工作台首页（改版）', () => {
  it('首屏先出骨架，不直接闪空态', () => {
    const root = mountView();

    expect(root.querySelector('.home__skeleton')).not.toBeNull();
    expect(root.querySelectorAll('.stat')).toHaveLength(0);
  });

  it('B-04：单项失败显示「—」并给出重试入口，绝不静默降级为 0', async () => {
    mocks.tasks.mockImplementation(async (kind: string) => ({
      rows: [],
      total: kind === 'wait' ? 3 : 7,
    }));
    mocks.unreadMessages
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValue(5);

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.stat')).toHaveLength(3),
    );

    expect(statValue(root, 0)).toBe('3');
    expect(statValue(root, 1)).toBe('—');
    expect(statValue(root, 2)).toBe('7');

    const failed = root.querySelectorAll('.stat')[1];
    expect(failed?.querySelector('.stat__error')?.textContent?.trim()).toBe(
      '操作失败，请稍后重试。',
    );
    const retry = failed?.querySelector<HTMLButtonElement>('.stat__retry');
    expect(retry?.getAttribute('aria-label')).toBe('重新加载未读');

    retry?.click();
    await vi.waitFor(() =>
      expect(mocks.unreadMessages).toHaveBeenCalledTimes(2),
    );
    await flush();

    expect(statValue(root, 1)).toBe('5');
    expect(root.querySelector('.stat__retry')).toBeNull();
  });

  it('B-03：推送到达后合并成一次未读重算，且重复触发不翻倍', async () => {
    mocks.unreadMessages.mockResolvedValueOnce(1).mockResolvedValue(2);

    const root = mountView();
    await vi.waitFor(() =>
      expect(mocks.unreadMessages).toHaveBeenCalledTimes(1),
    );
    await flush();
    expect(statValue(root, 1)).toBe('1');

    // SSE 与原生推送都会连发 message:received + messages:changed
    mocks.bus.emit('message:received', {});
    mocks.bus.emit('messages:changed', undefined);
    await vi.waitFor(() =>
      expect(mocks.unreadMessages).toHaveBeenCalledTimes(2),
    );
    await flush();

    expect(mocks.unreadMessages).toHaveBeenCalledTimes(2);
    expect(statValue(root, 1)).toBe('2');

    // 再来一轮同样的事件，数字仍然取服务端整体重算值，不会本地累加
    mocks.bus.emit('message:received', {});
    mocks.bus.emit('messages:changed', undefined);
    await vi.waitFor(() =>
      expect(mocks.unreadMessages).toHaveBeenCalledTimes(3),
    );
    await flush();

    expect(statValue(root, 1)).toBe('2');
  });

  it('未读口径与 Tabbar 角标同源（走 unreadMessages 聚合接口）', async () => {
    mountView();
    await vi.waitFor(() =>
      expect(mocks.unreadMessages).toHaveBeenCalledTimes(1),
    );

    expect(mocks.unreadMessages).toHaveBeenCalledWith();
    expect(mocks.tasks).toHaveBeenCalledWith('wait', {
      pageNum: 1,
      pageSize: 1,
    });
  });

  it('宫格入口颜色全部走 --mud-* 令牌，入口表不再写死 hex', async () => {
    mocks.routers.mockResolvedValue([
      menu('workflow/task/taskWaiting', '待办任务'),
    ]);

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.entry')).toHaveLength(3),
    );

    const icon = root.querySelector('.entry__icon');
    expect(icon?.getAttribute('style')).toContain(
      '--entry-color: var(--mud-color-primary)',
    );
    expect(root.textContent).toContain('待办任务');
    // 平台常驻入口同样使用令牌色
    const colors = [...root.querySelectorAll('.entry__icon')].map((node) =>
      node.getAttribute('style'),
    );
    expect(colors).toHaveLength(3);
    for (const color of colors) {
      expect(color).toContain('var(--mud-color-');
      expect(color).not.toMatch(/#[0-9a-f]{3,8}/i);
    }

    expect(entriesSource).not.toMatch(/#[0-9a-f]{3,8}/i);
  });

  it('B-21：首页不再暴露会话命名空间 / 消息通道 / clientId 等术语', async () => {
    for (const term of [
      '会话命名空间',
      '消息通道',
      'clientId',
      'CLIENT_ID',
      'APP_CLIENT_ID',
    ]) {
      expect(homeSource).not.toContain(term);
    }

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.stat')).toHaveLength(3),
    );

    expect(root.textContent).not.toContain('会话命名空间');
    expect(root.textContent).not.toContain('消息通道');
    expect(root.textContent).not.toContain('clientId');
  });

  it('全部数据源失败才落到整页错误态，并可整页重试', async () => {
    mocks.unreadMessages
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValue(1);
    mocks.tasks
      .mockRejectedValueOnce(new Error('boom'))
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValue({ rows: [], total: 0 });
    mocks.routers
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValue([]);
    mocks.projectionList
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValue({ items: [], pageNum: 1, pageSize: 5, total: 0 });

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.mud-error-state')).not.toBeNull(),
    );
    expect(root.querySelectorAll('.stat')).toHaveLength(0);

    root.querySelector<HTMLButtonElement>('.stub-button')?.click();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.stat')).toHaveLength(3),
    );
    expect(root.querySelector('.mud-error-state')).toBeNull();
  });

  it('卸载后摘除全部事件监听，不再触发任何请求', async () => {
    mountView();
    await vi.waitFor(() =>
      expect(mocks.unreadMessages).toHaveBeenCalledTimes(1),
    );
    await flush();

    for (const app of mounted.splice(0)) app.unmount();
    expect(mocks.bus.size('messages:changed')).toBe(0);
    expect(mocks.bus.size('message:received')).toBe(0);
    expect(mocks.bus.size('app:resume')).toBe(0);
    expect(mocks.bus.size('network:change')).toBe(0);

    mocks.bus.emit('message:received', {});
    mocks.bus.emit('messages:changed', undefined);
    mocks.bus.emit('app:resume', undefined);
    mocks.bus.emit('network:change', true);
    await new Promise((resolve) => setTimeout(resolve, 250));

    expect(mocks.unreadMessages).toHaveBeenCalledTimes(1);
    expect(mocks.tasks).toHaveBeenCalledTimes(2);
    expect(mocks.routers).toHaveBeenCalledTimes(1);
  });
});
