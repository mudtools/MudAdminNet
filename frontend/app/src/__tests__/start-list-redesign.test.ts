/* eslint-disable vue/one-component-per-file -- 测试替身集中定义，避免拆出无业务意义的组件文件。 */

import type { StartableDefinition } from '@mud/workflow/core';

import { createApp, nextTick } from 'vue';

import StartListView from '@/views/start/StartListView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  handlers: new Map<string, (payload?: unknown) => void>(),
  network: { online: true },
  off: vi.fn(),
  push: vi.fn(),
  showToast: vi.fn(),
  startable: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const Button = defineComponent({
    props: { plain: Boolean, size: String, type: String },
    emits: ['click'],
    setup(_, { emit, slots }) {
      return () =>
        h('button', { onClick: () => emit('click') }, slots.default?.());
    },
  });
  const Tag = defineComponent({
    props: { type: String },
    setup(_, { slots }) {
      return () => h('span', slots.default?.());
    },
  });
  return { Button, Tag, showToast: mocks.showToast };
});

vi.mock('@/components/MudPage.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: { title: String },
      setup(props, { slots }) {
        return () => h('div', [h('h1', props.title), slots.default?.()]);
      },
    }),
  };
});

vi.mock('@/components/MudPullRefresh.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: { disabled: Boolean, loading: Boolean },
      emits: ['refresh', 'update:loading'],
      setup(_, { emit, slots }) {
        return () =>
          h('div', [
            h(
              'button',
              { 'data-refresh': 'true', onClick: () => emit('refresh') },
              '刷新',
            ),
            slots.default?.(),
          ]);
      },
    }),
  };
});

vi.mock('@/components/MudSearchBar.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: { modelValue: String, placeholder: String },
      emits: ['search', 'update:modelValue'],
      setup(props, { emit }) {
        return () =>
          h('input', {
            'aria-label': props.placeholder,
            value: props.modelValue ?? '',
            onInput: (event: Event) =>
              emit(
                'update:modelValue',
                (event.target as HTMLInputElement).value,
              ),
          });
      },
    }),
  };
});

vi.mock('@/components/MudSectionTitle.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: { subtitle: String, title: String },
      setup(props) {
        return () => h('h2', props.title);
      },
    }),
  };
});

vi.mock('@/components/MudCard.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: { subtitle: String, title: String },
      setup(props, { slots }) {
        return () =>
          h('section', [
            h('h3', props.title),
            slots.extra?.(),
            slots.default?.(),
          ]);
      },
    }),
  };
});

vi.mock('@/components/MudEmptyState.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: { description: String, icon: String, title: String },
      setup(props) {
        return () =>
          h('div', [h('h2', props.title), h('p', props.description)]);
      },
    }),
  };
});

vi.mock('@/components/MudErrorState.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: { message: String, offline: Boolean },
      emits: ['retry'],
      setup(props, { emit }) {
        return () =>
          h('div', [
            h('h2', props.offline ? '网络连接已断开' : '加载失败'),
            h('p', { role: 'alert' }, props.message),
            h('button', { onClick: () => emit('retry') }, '重新加载'),
          ]);
      },
    }),
  };
});

vi.mock('@/components/MudSkeleton.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      setup() {
        return () => h('div', { 'data-skeleton': 'true' });
      },
    }),
  };
});

vi.mock('@/utils/inject', () => ({
  useAppEventBus: () => ({
    on: (name: string, handler: (payload?: unknown) => void) => {
      mocks.handlers.set(name, handler);
      return mocks.off;
    },
  }),
  useMobileApi: () => ({ listStartable: mocks.startable }),
  useNetwork: () => mocks.network,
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

async function flush(times = 4) {
  for (let index = 0; index < times; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await nextTick();
  }
}

function definition(overrides: Partial<StartableDefinition> = {}) {
  return {
    definitionId: '9007199254740993',
    flowCode: 'demo_leave',
    flowName: '请假申请',
    formType: 0,
    ...overrides,
  } as StartableDefinition;
}

function actionButton(root: HTMLElement, label: string) {
  return [...root.querySelectorAll('button')].find(
    (button) => button.textContent?.trim() === label,
  );
}

beforeEach(() => {
  vi.resetAllMocks();
  mocks.handlers.clear();
  mocks.network.online = true;
  mocks.startable.mockResolvedValue([]);
  mocks.push.mockResolvedValue(undefined);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('APP 发起流程列表（改版）', () => {
  it('在线表单点击进入端内通用表单路由', async () => {
    mocks.startable.mockResolvedValue([definition()]);
    const root = mountView();
    await flush();

    actionButton(root, '填写表单')?.click();
    await flush();

    expect(mocks.push).toHaveBeenCalledWith({
      name: 'start-form',
      params: { definitionId: '9007199254740993' },
      query: { flowName: '请假申请' },
    });
  });

  it('业务表单点击给中文提示且不跳转', async () => {
    mocks.startable.mockResolvedValue([
      definition({
        definitionId: '9007199254740994',
        flowCode: 'business',
        flowName: '业务申请',
        formPath: '/business/start',
        formType: 1,
      }),
    ]);
    const root = mountView();
    await flush();

    actionButton(root, '电脑端发起')?.click();
    await flush();

    expect(mocks.push).not.toHaveBeenCalled();
    expect(mocks.showToast).toHaveBeenCalledWith(
      expect.objectContaining({
        message: '「业务申请」使用业务表单，请在电脑端发起。',
      }),
    );
    expect(root.querySelector('[role="status"]')?.textContent).toContain(
      '「业务申请」使用业务表单，请在电脑端发起。',
    );
  });

  it('按分类分组渲染，未分类置底', async () => {
    mocks.startable.mockResolvedValue([
      definition({ definitionId: '1', flowName: '甲', categoryName: '行政' }),
      definition({ definitionId: '2', flowName: '乙', categoryName: '财务' }),
      definition({ definitionId: '3', flowName: '丙' }),
    ]);
    const root = mountView();
    await flush();

    const titles = [...root.querySelectorAll('h2')].map((node) =>
      node.textContent?.trim(),
    );
    expect(titles).toEqual(['行政', '财务', '未分类']);
  });

  it('搜索按流程名/表单名/编码/分类过滤', async () => {
    mocks.startable.mockResolvedValue([
      definition({ definitionId: '1', flowName: '请假申请' }),
      definition({
        definitionId: '2',
        flowName: '报销',
        flowCode: 'finance_claim',
      }),
    ]);
    const root = mountView();
    await flush();

    const input = root.querySelector('input');
    expect(input).not.toBeNull();
    if (!input) return;
    input.value = 'finance';
    input.dispatchEvent(new Event('input'));
    await flush();

    expect(root.textContent).toContain('报销');
    expect(root.textContent).not.toContain('请假申请');
  });

  it('搜索无结果时给出空态而不是空白', async () => {
    mocks.startable.mockResolvedValue([definition()]);
    const root = mountView();
    await flush();

    const input = root.querySelector('input');
    if (!input) throw new Error('缺少搜索框');
    input.value = '不存在的流程';
    input.dispatchEvent(new Event('input'));
    await flush();

    expect(root.textContent).toContain('没有匹配的流程');
    expect(root.textContent).toContain('换个关键词试试');
  });

  it('列表为空时展示明确空态', async () => {
    const root = mountView();
    await flush();
    expect(root.textContent).toContain('暂无可发起的流程');
    expect(root.textContent).toContain('当前账号没有可发起的流程');
  });

  it('加载失败时展示可读错误文案，不暴露原始异常', async () => {
    mocks.startable.mockRejectedValueOnce(new Error('服务不可用'));
    const root = mountView();
    await flush();

    const alert = root.querySelector('[role="alert"]')?.textContent ?? '';
    expect(alert).toContain('操作失败，请稍后重试。');
    expect(alert).not.toContain('服务不可用');
  });

  it('离线时展示离线态且不请求接口', async () => {
    mocks.network.online = false;
    const root = mountView();
    await flush();

    expect(mocks.startable).not.toHaveBeenCalled();
    expect(root.textContent).toContain('网络连接已断开');
    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      '网络已断开，请恢复连接后重试。',
    );
  });

  it('首次加载中展示骨架屏', async () => {
    mocks.startable.mockReturnValue(new Promise(() => {}));
    const root = mountView();
    await nextTick();

    expect(root.querySelector('[data-skeleton]')).not.toBeNull();
  });

  it('下拉刷新与 app:resume 都会重新拉取列表', async () => {
    mocks.startable.mockResolvedValue([definition()]);
    const root = mountView();
    await flush();
    expect(mocks.startable).toHaveBeenCalledTimes(1);

    root.querySelector<HTMLButtonElement>('[data-refresh]')?.click();
    await flush();
    expect(mocks.startable).toHaveBeenCalledTimes(2);

    mocks.handlers.get('app:resume')?.();
    await flush();
    expect(mocks.startable).toHaveBeenCalledTimes(3);
  });
});
