import type { MobileApi } from '@/api/client';
import type { NetworkMonitor } from '@/composables/network';
import type { MobileProjectionResolver } from '@/services/mobile-projection';
import type { SessionController } from '@/session/controller';
import type { MobileTaskDetail } from '@/types/mobile';
import type { ApplicationRuntime } from '@mud/core';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import {
  eventBusKey,
  mobileApiKey,
  networkKey,
  projectionKey,
  runtimeKey,
  sessionKey,
} from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import TaskDetailView from '@/views/tasks/TaskDetailView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mobileUi = vi.hoisted(() => ({ showToast: vi.fn() }));
const foundation = vi.hoisted(() => ({
  resolveStorageUrl: vi.fn(),
}));
const dicts = vi.hoisted(() => ({
  taskScope: [
    { label: '待办', value: 'wait' },
    { label: '抄送', value: 'copy' },
    { label: '已办', value: 'done' },
  ],
}));

vi.mock('@/adapters/mobile-ui', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/adapters/mobile-ui')>();
  return { ...actual, showToast: mobileUi.showToast };
});

vi.mock('@mud/foundation', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/foundation')>();
  foundation.resolveStorageUrl.mockImplementation(actual.resolveStorageUrl);
  return { ...actual, resolveStorageUrl: foundation.resolveStorageUrl };
});

vi.mock('@/utils/dict', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/utils/dict')>();
  const { computed } = await import('vue');
  return {
    ...actual,
    useDictOptions: () => computed(() => dicts.taskScope),
  };
});

const detail = vi.fn();
const markTaskRead = vi.fn();
const claim = vi.fn();
const complete = vi.fn();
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

const projection = {
  claim,
  complete,
  detail,
  list: vi.fn(),
  signature: vi.fn(),
  transfer: vi.fn(),
} as unknown as MobileProjectionResolver;

const api = { markTaskRead } as unknown as MobileApi;

const session = {
  get authenticated() {
    return authenticated;
  },
} as unknown as SessionController;

const runtime = {
  session: { namespace: 'task-detail-test' },
} as unknown as ApplicationRuntime;

function task(overrides: Partial<MobileTaskDetail> = {}): MobileTaskDetail {
  return {
    actions: [],
    attachments: [],
    createByName: '张三',
    createTime: '2026-11-22T10:00:00Z',
    flowName: '请假审批',
    formSections: [
      { fields: [{ label: '请假天数', value: 3 }], title: '申请信息' },
    ],
    id: '9007199254740993',
    instanceId: '9007199254740994',
    nodeName: '部门审批',
    readOnly: false,
    timeline: [
      {
        action: '提交',
        actor: '张三',
        comment: '请审批',
        time: '2026-11-22T10:00:00Z',
      },
    ],
    title: '请假申请',
    unread: false,
    version: 7,
    ...overrides,
  };
}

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
        meta: { hideTabbar: true },
      },
    ],
  });
}

async function mountDetail(
  kind: 'copy' | 'done' | 'wait' = 'wait',
  taskId = '9007199254740993',
) {
  const router = createTestRouter();
  await router.push(`/tasks/${kind}/${taskId}`);
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(TaskDetailView);
  app.use(router);
  app.provide(eventBusKey, events);
  app.provide(mobileApiKey, api);
  app.provide(networkKey, network);
  app.provide(projectionKey, projection);
  app.provide(runtimeKey, runtime);
  app.provide(sessionKey, session);
  app.mount(root);
  mounted.push(app);
  return { root, router };
}

async function flush() {
  for (let index = 0; index < 3; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await nextTick();
  }
}

function actionButton(root: HTMLElement, label: string) {
  const button = [...root.querySelectorAll('.action-panel button')].find(
    (item) => item.textContent?.trim() === label,
  );
  if (!button) throw new Error(`未找到办理按钮：${label}`);
  return button as HTMLButtonElement;
}

beforeEach(() => {
  // 原生构建会注入完整 HTTPS 地址，测试按"未配置基址"场景执行，需固定该变量保持自洽
  vi.stubEnv('VITE_API_BASE_URL', '');
  online = true;
  authenticated = true;
  window.localStorage.clear();
  mobileUi.showToast.mockClear();
  foundation.resolveStorageUrl.mockClear();
  detail.mockReset();
  detail.mockResolvedValue(task());
  markTaskRead.mockReset();
  markTaskRead.mockResolvedValue(true);
  claim.mockReset();
  claim.mockResolvedValue({ message: '认领成功', replayed: false });
  complete.mockReset();
  complete.mockResolvedValue({ message: '办理成功', replayed: false });
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端任务详情', () => {
  it('按加载中骨架、失败错误态与内容三态渲染', async () => {
    let resolveDetail: ((value: MobileTaskDetail) => void) | undefined;
    detail.mockReturnValueOnce(
      new Promise((resolve) => {
        resolveDetail = resolve;
      }),
    );
    const { root } = await mountDetail('wait');
    await nextTick();

    expect(root.querySelector('.mud-skeleton-group')).not.toBeNull();
    expect(root.querySelector('.task-detail')).toBeNull();

    resolveDetail?.(task());
    await flush();

    expect(root.querySelector('.mud-skeleton-group')).toBeNull();
    expect(root.querySelector('.task-detail')).not.toBeNull();
    expect(root.textContent).toContain('请假申请');
    expect(root.textContent).toContain('请假天数');
    // 任务范围文案取自 wf_task_scope 字典，不再在视图里硬编码中文映射
    expect(root.textContent).toContain('待办');

    detail.mockRejectedValueOnce(new Error('boom'));
    events.emit('app:resume', undefined);
    await flush();
    // 已有内容时失败只提示，不清空详情
    expect(root.textContent).toContain('请假申请');
  });

  it('首屏失败展示错误态并可重试', async () => {
    detail.mockRejectedValueOnce(new Error('boom'));
    const { root } = await mountDetail('wait');
    await flush();

    expect(root.querySelector('.mud-error-state')).not.toBeNull();
    expect(root.textContent).toContain('操作失败，请稍后重试。');

    root.querySelector<HTMLButtonElement>('.mud-error-state__retry')?.click();
    await flush();

    expect(detail).toHaveBeenCalledTimes(2);
    expect(root.textContent).toContain('请假申请');
  });

  it('抄送未读进入详情即标记已读，优先使用 hisTaskId，缺失时回退任务 id', async () => {
    detail.mockResolvedValueOnce(
      task({ hisTaskId: '9007199254740999', unread: true }),
    );
    const first = await mountDetail('copy');
    await flush();

    expect(markTaskRead).toHaveBeenCalledTimes(1);
    expect(markTaskRead).toHaveBeenLastCalledWith('9007199254740999');
    first.root.querySelector('.task-detail');

    markTaskRead.mockClear();
    detail.mockResolvedValueOnce(task({ unread: true }));
    const second = await mountDetail('copy', '9007199254740995');
    await flush();

    expect(markTaskRead).toHaveBeenCalledWith('9007199254740995');
    second.root.querySelector('.task-detail');

    markTaskRead.mockClear();
    detail.mockResolvedValueOnce(task({ unread: false }));
    await mountDetail('copy', '9007199254740996');
    await flush();

    expect(markTaskRead).not.toHaveBeenCalled();
  });

  it('标记已读失败必须提示，不能让用户误以为已读成功', async () => {
    detail.mockResolvedValue(task({ unread: true }));
    markTaskRead.mockRejectedValue(new Error('boom'));
    const { root } = await mountDetail('copy');
    await flush();

    expect(markTaskRead).toHaveBeenCalledTimes(1);
    expect(mobileUi.showToast).toHaveBeenCalledWith('操作失败，请稍后重试。');
    // 详情本身仍然正常展示
    expect(root.textContent).toContain('请假申请');
  });

  it('回到前台会重新拉取详情', async () => {
    const { root } = await mountDetail('wait');
    await flush();
    expect(detail).toHaveBeenCalledTimes(1);

    events.emit('app:resume', undefined);
    await flush();

    expect(detail).toHaveBeenCalledTimes(2);
    expect(root.textContent).toContain('请假申请');
  });

  it('认领成功后只重载详情，不跳回任务列表', async () => {
    detail.mockResolvedValue(
      task({ actions: [{ code: 'claim', label: '认领', type: 'claim' }] }),
    );
    const { root, router } = await mountDetail('wait');
    await flush();

    actionButton(root, '认领').click();
    await flush();

    expect(claim).toHaveBeenCalledTimes(1);
    expect(detail).toHaveBeenCalledTimes(2);
    expect(mobileUi.showToast).toHaveBeenCalledWith('认领成功');
    expect(router.currentRoute.value.name).toBe('task-detail');
  });

  it('办理成功才跳回待办任务列表', async () => {
    detail.mockResolvedValue(
      task({ actions: [{ code: 'approve', label: '同意', type: 'approve' }] }),
    );
    const { root, router } = await mountDetail('wait');
    await flush();

    actionButton(root, '同意').click();
    await flush();

    expect(complete).toHaveBeenCalledTimes(1);
    expect(mobileUi.showToast).toHaveBeenCalledWith('办理成功');
    expect(router.currentRoute.value.name).toBe('tasks');
    expect(router.currentRoute.value.params.kind).toBe('wait');
  });

  it('附件地址经 resolveStorageUrl 补基址后再渲染，非 http 协议直接剔除', async () => {
    foundation.resolveStorageUrl.mockImplementation((url?: null | string) =>
      url ? `https://api.test${url}` : '',
    );
    detail.mockResolvedValue(
      task({
        attachments: [
          { id: 'a1', name: '证明.pdf', size: 2048, url: '/upload/2026/a.pdf' },
          { id: 'a2', name: '脚本', size: 1, url: 'javascript:alert(1)' },
        ],
      }),
    );
    const { root } = await mountDetail('wait');
    await flush();

    expect(foundation.resolveStorageUrl).toHaveBeenCalledWith(
      '/upload/2026/a.pdf',
      '',
    );
    const links = [...root.querySelectorAll<HTMLAnchorElement>('.attachment')];
    expect(links).toHaveLength(1);
    expect(links[0]?.getAttribute('href')).toBe(
      'https://api.test/upload/2026/a.pdf',
    );
    expect(links[0]?.getAttribute('target')).toBe('_blank');
    expect(root.textContent).not.toContain('脚本');
  });
});
