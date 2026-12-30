/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 轻量组件替身集中定义，避免为测试拆出多个文件。 */

import { createApp, nextTick } from 'vue';

import { BIZ_NAMESPACE } from '@/config';
import { localeRuntime } from '@/locales';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import DashboardView from './index.vue';

const mocks = vi.hoisted(() => ({
  getMessageBox: vi.fn(),
  messageError: vi.fn(),
  myBusinessApps: vi.fn(),
  pageWaiting: vi.fn(),
  listStartable: vi.fn(),
  openBusinessForm: vi.fn(),
  push: vi.fn(),
  resolve: vi.fn(),
}));

vi.mock('@/api', () => ({
  myBusinessApps: mocks.myBusinessApps,
}));

vi.mock('@/api/system/message', () => ({
  getMessageBox: mocks.getMessageBox,
}));

vi.mock('@/api/workflow', () => ({
  workflowApiResolver: {
    start: { list: mocks.listStartable },
    task: { pageWaiting: mocks.pageWaiting },
  },
}));

vi.mock('@mud/workflow/core', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/workflow/core')>();
  return { ...actual, openBusinessForm: mocks.openBusinessForm };
});

vi.mock('@/stores', () => ({
  useUserStore: () => ({ userInfo: { realName: '测试用户' } }),
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: mocks.push, resolve: mocks.resolve }),
}));

vi.mock('@mud/ui/business', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/ui/business')>();
  const { defineComponent, h } = await import('vue');
  const StatCard = defineComponent({
    props: ['desc', 'title', 'value'],
    setup(props, { slots }) {
      return () =>
        h('section', { 'data-stat-title': props.title }, [
          h('span', String(props.title)),
          h('span', { 'data-stat-value': true }, String(props.value)),
          h('span', props.desc),
          slots.action?.(),
        ]);
    },
  });
  return { ...actual, StatCard };
});

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  const { defineComponent, h } = await import('vue');
  const Slot = defineComponent({
    setup(_, { slots }) {
      return () => h('div', slots.default?.());
    },
  });
  const Button = defineComponent({
    emits: ['click'],
    setup(_, { emit, slots }) {
      return () =>
        h('button', { onClick: () => emit('click') }, slots.default?.());
    },
  });
  const Card = defineComponent({
    props: ['title'],
    setup(props, { slots }) {
      return () => h('section', [h('h2', props.title), slots.default?.()]);
    },
  });
  const Empty = Object.assign(
    defineComponent({
      setup() {
        return () => h('div', '暂无数据');
      },
    }),
    { PRESENTED_IMAGE_SIMPLE: 'empty' },
  );
  const Alert = defineComponent({
    props: ['message', 'type'],
    setup(props) {
      return () =>
        h(
          'div',
          { 'data-alert-type': props.type },
          String(props.message ?? ''),
        );
    },
  });

  return {
    ...actual,
    Alert,
    Button,
    Card,
    Empty,
    Spin: Slot,
    Tag: Slot,
    message: { error: mocks.messageError },
  };
});

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(DashboardView);
  app.use(localeRuntime.i18n);
  app.mount(root);
  mounted.push(app);
  return root;
}

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
  await nextTick();
}

beforeEach(() => {
  vi.resetAllMocks();
  mocks.myBusinessApps.mockResolvedValue([]);
  mocks.getMessageBox.mockResolvedValue({
    hasMore: false,
    list: [],
    unreadCount: 0,
  });
  mocks.pageWaiting.mockResolvedValue({ rows: [], total: 0 });
  mocks.listStartable.mockResolvedValue([]);
  mocks.openBusinessForm.mockResolvedValue(true);
  localStorage.clear();
  mocks.push.mockResolvedValue(undefined);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('业务端工作台摘要', () => {
  it('字符串未读数按数值求和，不拼接为 0000', async () => {
    mocks.getMessageBox
      .mockResolvedValueOnce({
        hasMore: false,
        list: [],
        unreadCount: '1',
      })
      .mockResolvedValueOnce({
        hasMore: false,
        list: [],
        unreadCount: '2',
      })
      .mockResolvedValueOnce({
        hasMore: false,
        list: [],
        unreadCount: '3',
      });

    const root = mountView();
    await flush();

    expect(
      root.querySelector('[data-stat-title="未读消息"] [data-stat-value]')
        ?.textContent,
    ).toBe('6');
  });

  it('常用流程保留雪花 ID 字符串并跳转到指定发起项', async () => {
    mocks.listStartable.mockResolvedValue([
      {
        definitionId: '1761400000000020001',
        flowCode: 'demo_leave',
        flowName: '请假申请',
        formType: 0,
      },
    ]);

    const root = mountView();
    await flush();
    const start = [...root.querySelectorAll('button')].find((candidate) =>
      candidate.textContent?.includes('请假申请'),
    );
    if (!start) throw new Error('未找到常用流程卡片');
    start.click();

    expect(mocks.push).toHaveBeenCalledWith(
      '/workflow/form/start?definitionId=1761400000000020001',
    );
  });

  it('常用流程按本地使用记录排序并最多展示六项', async () => {
    localStorage.setItem(
      `${BIZ_NAMESPACE}:start:usage`,
      JSON.stringify({
        '1761400000000020002': { count: 8, lastAt: 20 },
        '1761400000000020003': { count: 3, lastAt: 10 },
      }),
    );
    mocks.listStartable.mockResolvedValue(
      Array.from({ length: 8 }, (_, index) => ({
        definitionId: String(1761400000000020000n + BigInt(index + 1)),
        flowCode: `flow_${index}`,
        flowName: `流程${index}`,
        formType: 0,
      })),
    );
    const root = mountView();
    await flush();

    const cards = [...root.querySelectorAll('.start-flow-card')];
    expect(cards).toHaveLength(6);
    expect(cards[0]?.textContent).toContain('流程1');
    expect(cards[1]?.textContent).toContain('流程2');
  });

  it('业务流程直达受信业务路由，不再绕行发起中心', async () => {
    mocks.listStartable.mockResolvedValue([
      {
        definitionId: '1761400000000020001',
        flowCode: 'demo_leave',
        flowName: '请假申请',
        formPath: '/workflow/leave/start',
        formType: 1,
      },
    ]);
    const root = mountView();
    await flush();
    root.querySelector<HTMLButtonElement>('.start-flow-card')?.click();
    await flush();

    expect(mocks.openBusinessForm).toHaveBeenCalledWith(expect.anything(), {
      definitionId: '1761400000000020001',
      flowCode: 'demo_leave',
      formPath: '/workflow/leave/start',
      from: 'dashboard',
    });
    expect(mocks.push).not.toHaveBeenCalled();
  });

  it('常用流程独立请求失败时隐藏卡片且不阻塞其他摘要', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    mocks.listStartable.mockRejectedValue(new Error('startable unavailable'));
    const root = mountView();
    await flush();

    expect(root.textContent).not.toContain('常用流程');
    expect(root.textContent).toContain('我的待办');
    expect(root.textContent).toContain('最新公告');
  });

  it('统计卡操作区保留待办与消息中心跳转', async () => {
    const root = mountView();
    await flush();

    const clickButton = (text: string) => {
      const element = [...root.querySelectorAll('button')].find((candidate) =>
        candidate.textContent?.includes(text),
      );
      if (!element) throw new Error(`未找到按钮：${text}`);
      element.click();
    };

    clickButton('查看待办');
    clickButton('消息中心');

    expect(mocks.push).toHaveBeenNthCalledWith(1, '/task/taskWaiting');
    expect(mocks.push).toHaveBeenNthCalledWith(2, '/messages');
  });

  it('应用入口按路径与菜单 query 参数跳转', async () => {
    mocks.myBusinessApps.mockResolvedValue([
      {
        id: '1',
        name: '合同门户',
        entry: {
          menuId: '101',
          mobile: false,
          path: '/contract/list',
          queryParam: '{"status":"open"}',
        },
      },
    ]);
    mocks.resolve.mockReturnValue({
      name: 'ContractList',
      path: '/contract/list',
      query: { tab: 'all' },
    });

    const root = mountView();
    await flush();

    const button = [...root.querySelectorAll('button')].find((candidate) =>
      candidate.textContent?.includes('进入应用'),
    );
    if (!button) throw new Error('未找到进入应用按钮');
    button.click();

    expect(mocks.push).toHaveBeenCalledWith({
      path: '/contract/list',
      query: { tab: 'all', status: 'open' },
    });
  });

  it('待办接口失败时展示摘要警告且不影响公告列表', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    mocks.pageWaiting.mockRejectedValue(new Error('workflow down'));
    const root = mountView();
    await flush();

    expect(root.textContent).toContain('部分工作台摘要加载失败');
    expect(root.textContent).toContain('最新公告');
  });

  it('应用入口未注册时提示且不跳转', async () => {
    mocks.myBusinessApps.mockResolvedValue([
      {
        id: 'missing',
        name: '影子应用',
        entry: { path: '/shadow/app' },
      },
    ]);
    mocks.resolve.mockReturnValue({ name: 'FallbackNotFound' });

    const root = mountView();
    await flush();
    const button = [...root.querySelectorAll('button')].find((candidate) =>
      candidate.textContent?.includes('进入应用'),
    );
    if (!button) throw new Error('未找到进入应用按钮');
    button.click();
    await flush();

    expect(mocks.messageError).toHaveBeenCalledWith(
      expect.stringContaining('应用入口暂不可用'),
    );
    expect(mocks.push).not.toHaveBeenCalled();
  });
});
