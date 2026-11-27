/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 轻量组件替身集中定义，避免为测试拆出多个文件。 */

import { createApp, nextTick } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import DashboardView from './index.vue';

const mocks = vi.hoisted(() => ({
  getMessageBox: vi.fn(),
  myBusinessApps: vi.fn(),
  pageWaiting: vi.fn(),
  push: vi.fn(),
}));

vi.mock('@/api', () => ({
  myBusinessApps: mocks.myBusinessApps,
}));

vi.mock('@/api/system/message', () => ({
  getMessageBox: mocks.getMessageBox,
}));

vi.mock('@/api/workflow', () => ({
  workflowApiResolver: { task: { pageWaiting: mocks.pageWaiting } },
}));

vi.mock('@/stores', () => ({
  useUserStore: () => ({ userInfo: { realName: '测试用户' } }),
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: mocks.push }),
}));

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
  const Empty = Object.assign(
    defineComponent({
      setup() {
        return () => h('div', '暂无数据');
      },
    }),
    { PRESENTED_IMAGE_SIMPLE: 'empty' },
  );
  const Statistic = defineComponent({
    props: ['title', 'value'],
    setup(props) {
      return () =>
        h('section', { 'data-statistic-title': props.title }, [
          h('span', String(props.title)),
          h('span', { 'data-statistic-value': true }, String(props.value)),
        ]);
    },
  });

  return {
    ...actual,
    Alert: Slot,
    Button,
    Card: Slot,
    Empty,
    Spin: Slot,
    Statistic,
    Tag: Slot,
    message: { error: vi.fn() },
  };
});

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(DashboardView);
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
  mocks.pageWaiting.mockResolvedValue({ rows: [], total: 0 });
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
      root.querySelector(
        '[data-statistic-title="未读消息"] [data-statistic-value]',
      )?.textContent,
    ).toBe('6');
  });
});
