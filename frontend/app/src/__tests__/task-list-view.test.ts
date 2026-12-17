import type { NetworkMonitor } from '@/composables/network';
import type { MobileProjectionResolver } from '@/services/mobile-projection';
import type { MobileTaskSummary } from '@/types/mobile';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { eventBusKey, networkKey, projectionKey } from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import TaskListView from '@/views/tasks/TaskListView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

function summary(
  overrides: Partial<MobileTaskSummary> = {},
): MobileTaskSummary {
  return {
    createByName: '张三',
    createTime: '2026-11-22T10:00:00Z',
    flowName: '请假审批',
    id: '9007199254740993',
    instanceId: '9007199254740994',
    nodeName: '部门审批',
    title: '请假申请',
    unread: false,
    ...overrides,
  };
}

function pageOf(items: MobileTaskSummary[]) {
  return { items, pageNum: 1, pageSize: 15, total: items.length };
}

const list = vi.fn();
const dicts = vi.hoisted(() => ({
  taskScope: [
    { label: '待办', value: 'wait' },
    { label: '抄送', value: 'copy' },
    { label: '已办', value: 'done' },
  ],
}));

vi.mock('@/utils/dict', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/utils/dict')>();
  const { computed } = await import('vue');
  return {
    ...actual,
    useDictOptions: () => computed(() => dicts.taskScope),
  };
});

const mounted: ReturnType<typeof createApp>[] = [];
const events = createAppEventBus();
let online = true;

const network = {
  get online() {
    return online;
  },
  source: 'h5',
  start: async () => undefined,
  stop: async () => undefined,
} satisfies NetworkMonitor;

const projection = {
  claim: vi.fn(),
  complete: vi.fn(),
  detail: vi.fn(),
  list,
  signature: vi.fn(),
  transfer: vi.fn(),
} as unknown as MobileProjectionResolver;

function createTestRouter() {
  const stub = { render: () => null };
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: stub },
      { path: '/tasks/:kind(wait|copy|done)', name: 'tasks', component: stub },
      {
        path: '/tasks/:kind(wait|copy|done)/:taskId',
        name: 'task-detail',
        component: stub,
      },
    ],
  });
}

async function mountList(kind: 'copy' | 'done' | 'wait' = 'wait') {
  const router = createTestRouter();
  await router.push(`/tasks/${kind}`);
  await router.isReady();
  // Vant PullRefresh 以滚动父节点判断「是否在顶部」，包一层可滚动容器才能模拟下拉
  const scroller = document.createElement('div');
  scroller.style.overflowY = 'auto';
  document.body.append(scroller);
  const root = document.createElement('div');
  scroller.append(root);
  const app = createApp(TaskListView);
  app.use(router);
  app.provide(eventBusKey, events);
  app.provide(networkKey, network);
  app.provide(projectionKey, projection);
  app.mount(root);
  mounted.push(app);
  return { root, router };
}

function segmented(root: HTMLElement, label: string) {
  const button = [...root.querySelectorAll('.mud-segmented__item')].find(
    (item) => item.textContent?.trim() === label,
  );
  if (!button) throw new Error(`未找到分段项：${label}`);
  return button as HTMLButtonElement;
}

async function flush() {
  for (let index = 0; index < 3; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await nextTick();
  }
}

/** 模拟 Vant PullRefresh 的一次完整下拉：起点在顶部、纵向拖动超过松手阈值。 */
async function pullDown(root: HTMLElement) {
  const track = root.querySelector('.van-pull-refresh__track');
  if (!track) throw new Error('未渲染下拉刷新轨道');
  const touch = (type: string, clientY: number) => {
    const event = new Event(type, { bubbles: true, cancelable: true });
    Object.defineProperty(event, 'touches', {
      configurable: true,
      value: [{ clientX: 0, clientY }],
    });
    track.dispatchEvent(event);
  };
  touch('touchstart', 0);
  touch('touchmove', 120);
  await nextTick();
  touch('touchend', 120);
  await flush();
}

beforeEach(() => {
  online = true;
  list.mockReset();
  list.mockResolvedValue(pageOf([summary()]));
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
  vi.useRealTimers();
});

describe('移动端任务列表', () => {
  it('切换待办/抄送/已办会按新 kind 重新拉取第一页', async () => {
    const { root, router } = await mountList('wait');
    await flush();

    expect(list).toHaveBeenCalledTimes(1);
    expect(list).toHaveBeenLastCalledWith('wait', {
      keyword: undefined,
      pageNum: 1,
      pageSize: 15,
    });

    segmented(root, '抄送').click();
    await flush();

    expect(router.currentRoute.value.params.kind).toBe('copy');
    expect(list).toHaveBeenCalledTimes(2);
    expect(list).toHaveBeenLastCalledWith('copy', {
      keyword: undefined,
      pageNum: 1,
      pageSize: 15,
    });

    segmented(root, '已办').click();
    await flush();

    expect(list).toHaveBeenCalledTimes(3);
    expect(list).toHaveBeenLastCalledWith('done', {
      keyword: undefined,
      pageNum: 1,
      pageSize: 15,
    });
  });

  it('下拉刷新重置分页重新请求，而不是接着加载下一页', async () => {
    const { root } = await mountList('wait');
    await flush();

    await pullDown(root);

    expect(list).toHaveBeenCalledTimes(2);
    expect(list).toHaveBeenLastCalledWith('wait', {
      keyword: undefined,
      pageNum: 1,
      pageSize: 15,
    });
  });

  it('断网时不发请求，且保留已有列表不清空', async () => {
    const { root } = await mountList('wait');
    await flush();
    expect(root.textContent).toContain('请假申请');

    online = false;
    segmented(root, '已办').click();
    await flush();

    expect(list).toHaveBeenCalledTimes(1);
    expect(root.textContent).toContain('请假申请');
    // 已有数据时离线提示只走 List 的错误条，不清空列表，且必须透出离线原因
    expect(root.textContent).toContain('网络已断开，请恢复连接后重试。');
  });

  it('回到前台刷新时保留旧数据，响应回来后才整体替换', async () => {
    const { root } = await mountList('wait');
    await flush();

    let resolveNext: ((value: ReturnType<typeof pageOf>) => void) | undefined;
    list.mockReturnValueOnce(
      new Promise((resolve) => {
        resolveNext = resolve;
      }),
    );

    events.emit('app:resume', undefined);
    await flush();

    // 请求在途：旧数据仍在，不能退回骨架屏
    expect(list).toHaveBeenCalledTimes(2);
    expect(root.textContent).toContain('请假申请');
    expect(root.querySelector('.mud-skeleton-group')).toBeNull();

    resolveNext?.(pageOf([summary({ id: '2', title: '报销申请' })]));
    await flush();

    expect(root.textContent).toContain('报销申请');
    expect(root.textContent).not.toContain('请假申请');
  });

  it('搜索关键词按 300ms 防抖，只在停顿后发起一次请求', async () => {
    vi.useFakeTimers();
    const { root } = await mountList('wait');
    await vi.advanceTimersByTimeAsync(0);
    expect(list).toHaveBeenCalledTimes(1);

    const input = root.querySelector<HTMLInputElement>('input[type="search"]');
    if (!input) throw new Error('未渲染搜索输入框');
    input.value = '请假';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    await vi.advanceTimersByTimeAsync(299);
    expect(list).toHaveBeenCalledTimes(1);

    await vi.advanceTimersByTimeAsync(1);
    expect(list).toHaveBeenCalledTimes(2);
    expect(list).toHaveBeenLastCalledWith('wait', {
      keyword: '请假',
      pageNum: 1,
      pageSize: 15,
    });

    // 去空格后与已应用关键词相同，不重复请求
    input.value = '请假 ';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    await vi.advanceTimersByTimeAsync(300);
    expect(list).toHaveBeenCalledTimes(2);
  });

  it('抄送未读红点只在抄送列表出现', async () => {
    list.mockResolvedValue(pageOf([summary({ unread: true })]));
    const { root } = await mountList('wait');
    await flush();

    expect(root.querySelector('.mud-list-item__dot')).toBeNull();

    segmented(root, '抄送').click();
    await flush();

    expect(root.querySelector('.mud-list-item__dot')).not.toBeNull();

    segmented(root, '已办').click();
    await flush();

    expect(root.querySelector('.mud-list-item__dot')).toBeNull();
  });

  it('首屏加载失败展示可重试的错误态，重试后恢复列表', async () => {
    list.mockRejectedValueOnce(new Error('boom'));
    const { root } = await mountList('wait');
    await flush();

    expect(root.querySelector('.mud-error-state')).not.toBeNull();
    expect(root.textContent).toContain('操作失败，请稍后重试。');

    root.querySelector<HTMLButtonElement>('.mud-error-state__retry')?.click();
    await flush();

    expect(list).toHaveBeenCalledTimes(2);
    expect(root.textContent).toContain('请假申请');
  });
});
