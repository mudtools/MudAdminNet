/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 测试替身集中定义，避免拆出无业务意义的组件文件。 */

import type { StartableDefinition } from '@mud/workflow/core';

import { createApp, nextTick } from 'vue';

import StartListView from '@/views/start/StartListView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  off: vi.fn(),
  push: vi.fn(),
  resolveRoute: vi.fn(),
  showToast: vi.fn(),
  startable: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const Slot = defineComponent({
    setup(_, { slots }) {
      return () => h('div', slots.default?.());
    },
  });
  const Empty = defineComponent({
    props: ['description'],
    setup: (props) => () => h('p', props.description),
  });
  const Button = defineComponent({
    emits: ['click'],
    setup(_, { emit, slots }) {
      return () =>
        h('button', { onClick: () => emit('click') }, slots.default?.());
    },
  });
  return {
    Button,
    Empty,
    Loading: Slot,
    PullRefresh: Slot,
    Tag: Slot,
    showToast: mocks.showToast,
  };
});

vi.mock('@/components/ErrorState.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: ['message'],
      setup: (props) => () => h('p', { role: 'alert' }, props.message),
    }),
  };
});
vi.mock('@/components/PageHeader.vue', async () => {
  const { defineComponent } = await import('vue');
  return { default: defineComponent({ render: () => null }) };
});
vi.mock('@/utils/inject', () => ({
  useAppEventBus: () => ({ on: vi.fn(() => mocks.off) }),
  useMobileApi: () => ({ listStartable: mocks.startable }),
  useNetwork: () => ({ online: true }),
}));
vi.mock('@/utils/route', () => ({
  resolveRegisteredAppRoute: mocks.resolveRoute,
}));
vi.mock('vue-router', () => ({
  useRouter: () => ({ push: mocks.push }),
}));

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(StartListView);
  app.mount(root);
  mounted.push(app);
  return root;
}

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
  await nextTick();
}

function definition(overrides: Partial<StartableDefinition> = {}) {
  return {
    definitionId: '9007199254740993',
    flowCode: 'demo_leave',
    flowName: '请假申请',
    formType: 0,
    ...overrides,
  };
}

beforeEach(() => {
  vi.resetAllMocks();
  mocks.startable.mockResolvedValue([]);
  mocks.resolveRoute.mockReturnValue(null);
  mocks.push.mockResolvedValue(undefined);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('APP 发起流程列表', () => {
  it('在线表单只展示电脑端提示，不伪装成移动填写能力', async () => {
    mocks.startable.mockResolvedValue([definition()]);
    const root = mountView();
    await flush();

    expect(root.textContent).toContain('请假申请');
    expect(root.textContent).toContain('请在电脑端发起');
    expect(root.querySelector('button')).toBeNull();
    expect(mocks.push).not.toHaveBeenCalled();
  });

  it('未注册移动路由的业务表单不跳转', async () => {
    mocks.startable.mockResolvedValue([
      definition({
        flowCode: 'business',
        flowName: '业务申请',
        formPath: '/business/start',
        formType: 1,
      }),
    ]);
    const root = mountView();
    await flush();

    expect(root.textContent).toContain('请前往电脑端');
    expect(root.textContent).not.toContain('请在电脑端发起');
    expect(root.querySelector('button')).toBeNull();
  });

  it('已注册业务表单携带字符串 definitionId 跳转', async () => {
    mocks.startable.mockResolvedValue([
      definition({
        flowCode: 'business',
        flowName: '业务申请',
        formPath: '/business/start',
        formType: 1,
      }),
    ]);
    mocks.resolveRoute.mockReturnValue('/business/start');
    const root = mountView();
    await flush();

    root.querySelector<HTMLButtonElement>('button')?.click();
    await flush();

    expect(mocks.resolveRoute).toHaveBeenCalledWith(
      expect.anything(),
      '/business/start',
    );
    expect(mocks.push).toHaveBeenCalledWith({
      path: '/business/start',
      query: {
        definitionId: '9007199254740993',
        flowCode: 'business',
        from: 'start-center',
      },
    });
  });

  it('列表为空时展示明确空态', async () => {
    const root = mountView();
    await flush();
    expect(root.textContent).toContain('暂无可发起的流程');
  });

  it('加载失败时展示可读错误文案，不直接暴露原始异常', async () => {
    mocks.startable.mockRejectedValueOnce(new Error('服务不可用'));
    const root = mountView();
    await flush();

    const alert = root.querySelector('[role="alert"]')?.textContent ?? '';
    expect(alert).toContain('操作失败，请稍后重试。');
    expect(alert).not.toContain('服务不可用');
  });
});
