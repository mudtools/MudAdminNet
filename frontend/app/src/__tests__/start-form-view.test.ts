/* eslint-disable vue/one-component-per-file -- 测试替身集中定义，避免拆出无业务意义的组件文件。 */

import type { FlowFormVo } from '@mud/contracts/workflow';

import { createApp, nextTick } from 'vue';

import StartFormView from '@/views/start/StartFormView.vue';
import { BusinessException } from '@mud/contracts/http';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  clearOptionCache: vi.fn(),
  network: { online: true },
  off: vi.fn(),
  push: vi.fn(),
  route: {
    params: { definitionId: '9007199254740993' },
    query: { flowName: '请假申请' },
  },
  showToast: vi.fn(),
  startOnlineForm: vi.fn(),
  startableForm: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const Button = defineComponent({
    props: {
      disabled: Boolean,
      loading: Boolean,
      plain: Boolean,
      round: Boolean,
      type: String,
    },
    emits: ['click'],
    setup(props, { emit, slots }) {
      return () =>
        h(
          'button',
          {
            disabled: props.disabled || props.loading,
            onClick: () => emit('click'),
          },
          slots.default?.(),
        );
    },
  });
  const Field = defineComponent({
    props: {
      disabled: Boolean,
      label: String,
      maxlength: [Number, String],
      modelValue: String,
      placeholder: String,
    },
    emits: ['update:modelValue'],
    setup(props, { emit }) {
      return () =>
        h('input', {
          value: props.modelValue ?? '',
          onInput: (event: Event) =>
            emit('update:modelValue', (event.target as HTMLInputElement).value),
        });
    },
  });
  return { Button, Field, showToast: mocks.showToast };
});

vi.mock('@/components/MudPage.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      setup(_, { slots }) {
        return () => h('div', [slots.default?.(), slots.footer?.()]);
      },
    }),
  };
});

vi.mock('@/components/MudActionBar.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      setup(_, { slots }) {
        return () => h('div', slots.default?.());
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
            props.title ? h('h3', props.title) : null,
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
      setup(props, { slots }) {
        return () =>
          h('div', [
            h('h2', props.title),
            h('p', props.description),
            slots.action?.(),
          ]);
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

vi.mock('@/views/start/components/StartFormNodes.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: {
        basePath: String,
        disabled: Boolean,
        errors: Object,
        nodes: Array,
        scope: Object,
      },
      setup(props) {
        return () =>
          h('div', { 'data-nodes': String(props.nodes?.length ?? 0) });
      },
    }),
  };
});

vi.mock('@/services/start-form-options', () => ({
  clearStartFormOptionCache: mocks.clearOptionCache,
}));

vi.mock('@/utils/inject', () => ({
  useAppEventBus: () => ({ on: vi.fn(() => mocks.off) }),
  useMobileApi: () => ({
    startOnlineForm: mocks.startOnlineForm,
    startableForm: mocks.startableForm,
  }),
  useNetwork: () => mocks.network,
  useRuntime: () => ({ session: { namespace: 'start-form-test' } }),
}));

vi.mock('vue-router', () => ({
  useRoute: () => mocks.route,
  useRouter: () => ({ push: mocks.push }),
}));

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(StartFormView);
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

function submitButton(root: HTMLElement) {
  return [...root.querySelectorAll('button')].find(
    (button) => button.textContent?.trim() === '提交发起',
  );
}

function clickSubmit(root: HTMLElement) {
  const button = submitButton(root);
  if (!button) throw new Error('未找到「提交发起」按钮');
  button.click();
}

/** 在线表单详情：formType=0 + 表单内容 + 发起上下文。 */
function onlineForm(overrides: Partial<FlowFormVo> = {}): FlowFormVo {
  return {
    id: '9001',
    formName: '请假表单',
    formType: 0,
    formContent: JSON.stringify({
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '1.0',
      rule: [
        { type: 'input', field: 'name', title: '姓名' },
        { type: 'input', field: 'secret', title: '机密' },
      ],
      option: {},
    }),
    startContext: { designRevision: '12', formVersionId: '7' },
    ...overrides,
  } as unknown as FlowFormVo;
}

const DRAFT_KEY = 'mud:start-form-test:start:draft:9007199254740993:9001';

function buttonByText(root: HTMLElement, text: string) {
  return [...root.querySelectorAll('button')].find(
    (button) => button.textContent?.trim() === text,
  );
}

beforeEach(() => {
  vi.resetAllMocks();
  window.localStorage.clear();
  mocks.route.params = { definitionId: '9007199254740993' };
  mocks.route.query = { flowName: '请假申请' };
  mocks.network.online = true;
  mocks.startableForm.mockResolvedValue(onlineForm());
  mocks.startOnlineForm.mockResolvedValue({ instanceId: '77' });
  mocks.push.mockResolvedValue(undefined);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('APP 在线表单发起页', () => {
  it('提交时带详情修订号与发起幂等键，成功后给明确反馈', async () => {
    const root = mountView();
    await flush();

    clickSubmit(root);
    await flush();

    expect(mocks.startOnlineForm).toHaveBeenCalledTimes(1);
    const [payload, meta] = mocks.startOnlineForm.mock.calls[0] as [
      Record<string, unknown>,
      { idempotencyKey: string },
    ];
    expect(payload.definitionId).toBe('9007199254740993');
    expect(payload.expectedRevision).toBe('12');
    expect(payload.businessTitle).toBe('请假申请');
    expect(payload.formData).toEqual({ name: '', secret: '' });
    expect(meta.idempotencyKey).toMatch(
      /^mud-workflow:start:9007199254740993:.+$/,
    );
    expect(mocks.showToast).toHaveBeenCalledWith('发起成功');
    expect(root.textContent).toContain('发起成功');
    expect(root.textContent).toContain('实例编号：77');
  });

  it('提交中重复点击只发起一次（防重）', async () => {
    let resolveStart: (value: unknown) => void = () => {};
    mocks.startOnlineForm.mockReturnValue(
      new Promise((resolve) => {
        resolveStart = resolve;
      }),
    );
    const root = mountView();
    await flush();

    clickSubmit(root);
    clickSubmit(root);
    clickSubmit(root);
    await flush();

    expect(mocks.startOnlineForm).toHaveBeenCalledTimes(1);

    resolveStart({ instanceId: '78' });
    await flush();
    expect(root.textContent).toContain('实例编号：78');
  });

  it('失败后给出原因并可重试，重试复用同一幂等键', async () => {
    mocks.startOnlineForm
      .mockRejectedValueOnce(new BusinessException(500, '服务繁忙，请稍后再试'))
      .mockResolvedValueOnce({ instanceId: '79' });
    const root = mountView();
    await flush();

    clickSubmit(root);
    await flush();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      '服务繁忙，请稍后再试',
    );

    clickSubmit(root);
    await flush();

    expect(mocks.startOnlineForm).toHaveBeenCalledTimes(2);
    const first = mocks.startOnlineForm.mock.calls[0]?.[1] as {
      idempotencyKey: string;
    };
    const second = mocks.startOnlineForm.mock.calls[1]?.[1] as {
      idempotencyKey: string;
    };
    expect(second.idempotencyKey).toBe(first.idempotencyKey);
    expect(root.textContent).toContain('实例编号：79');
  });

  it('成功后再次发起会换新的幂等键（不复用上一单）', async () => {
    const root = mountView();
    await flush();

    clickSubmit(root);
    await flush();
    const first = mocks.startOnlineForm.mock.calls[0]?.[1] as {
      idempotencyKey: string;
    };

    // 成功后按钮区切换为「返回发起列表 / 查看待办」，重新挂载模拟第二次进入。
    for (const app of mounted.splice(0)) app.unmount();
    const second = mountView();
    await flush();
    clickSubmit(second);
    await flush();

    const next = mocks.startOnlineForm.mock.calls[1]?.[1] as {
      idempotencyKey: string;
    };
    expect(next.idempotencyKey).not.toBe(first.idempotencyKey);
  });

  it('字段权限为 hidden 的字段不随表单提交', async () => {
    mocks.startableForm.mockResolvedValue(
      onlineForm({
        startContext: {
          designRevision: '12',
          formVersionId: '7',
          fieldPermissions: '{"secret":"hidden"}',
        },
      } as unknown as Partial<FlowFormVo>),
    );
    const root = mountView();
    await flush();

    clickSubmit(root);
    await flush();

    const [payload] = mocks.startOnlineForm.mock.calls[0] as [
      { formData: Record<string, unknown> },
    ];
    expect(payload.formData).toEqual({ name: '' });
  });

  it('必填项未填写时拦截提交并给出中文提示', async () => {
    mocks.startableForm.mockResolvedValue(
      onlineForm({
        formContent: JSON.stringify({
          schemaVersion: 1,
          engine: 'form-create',
          engineVersion: '1.0',
          rule: [
            {
              type: 'input',
              field: 'name',
              title: '姓名',
              validate: [{ required: true }],
            },
          ],
          option: {},
        }),
      } as unknown as Partial<FlowFormVo>),
    );
    const root = mountView();
    await flush();

    clickSubmit(root);
    await flush();

    expect(mocks.startOnlineForm).not.toHaveBeenCalled();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      '请完善表单：请填写姓名',
    );
  });

  it('端内无法填写的必填字段显式拦截，不静默丢字段', async () => {
    mocks.startableForm.mockResolvedValue(
      onlineForm({
        formContent: JSON.stringify({
          schemaVersion: 1,
          engine: 'form-create',
          engineVersion: '1.0',
          rule: [
            {
              type: 'tree',
              field: 'category',
              title: '分类树',
              validate: [{ required: true }],
            },
          ],
          option: {},
        }),
      } as unknown as Partial<FlowFormVo>),
    );
    const root = mountView();
    await flush();

    // 不支持的字段必须在页面上显式列出
    expect(root.textContent).toContain('部分字段无法在移动端填写');
    expect(root.textContent).toContain('分类树（树形控件）');

    clickSubmit(root);
    await flush();

    expect(mocks.startOnlineForm).not.toHaveBeenCalled();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      '表单包含移动端无法填写的必填字段：分类树（树形控件），请在电脑端发起。',
    );
  });

  it('缺少 startContext.designRevision 时拒绝提交而不是回退列表值', async () => {
    mocks.startableForm.mockResolvedValue(
      onlineForm({ startContext: undefined } as unknown as Partial<FlowFormVo>),
    );
    const root = mountView();
    await flush();

    clickSubmit(root);
    await flush();

    expect(mocks.startOnlineForm).not.toHaveBeenCalled();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      '流程信息已过期',
    );
  });

  it('业务表单（formType=1）给可解释的中文提示，不发起也不白屏', async () => {
    mocks.startableForm.mockResolvedValue(
      onlineForm({ formType: 1 } as unknown as Partial<FlowFormVo>),
    );
    const root = mountView();
    await flush();

    expect(root.textContent).toContain('需要在电脑端发起');
    expect(root.textContent).toContain('该流程使用业务表单，请在电脑端发起。');
    expect(root.querySelector('[data-nodes]')).toBeNull();
    expect(submitButton(root)).toBeUndefined();
    expect(mocks.startOnlineForm).not.toHaveBeenCalled();
  });

  it('后端以「未绑定在线表单」拒绝时同样落到业务表单提示', async () => {
    mocks.startableForm.mockRejectedValue(
      new BusinessException(500, '该流程未绑定在线表单，请使用业务页面发起'),
    );
    const root = mountView();
    await flush();

    expect(root.textContent).toContain('需要在电脑端发起');
    expect(root.textContent).toContain('该流程使用业务表单，请在电脑端发起。');
    expect(mocks.startOnlineForm).not.toHaveBeenCalled();
  });

  it('加载失败时展示可读错误文案并可重试', async () => {
    mocks.startableForm.mockRejectedValueOnce(new Error('服务不可用'));
    const root = mountView();
    await flush();

    const alert = root.querySelector('[role="alert"]')?.textContent ?? '';
    expect(alert).toContain('操作失败，请稍后重试。');
    expect(alert).not.toContain('服务不可用');
    expect(submitButton(root)).toBeUndefined();

    mocks.startableForm.mockResolvedValue(onlineForm());
    root.querySelector<HTMLButtonElement>('button')?.click();
    await flush();

    expect(submitButton(root)).toBeDefined();
  });

  it('进入表单恢复本地草稿，提交成功后清除草稿', async () => {
    window.localStorage.setItem(
      DRAFT_KEY,
      JSON.stringify({
        formData: { name: '张三', secret: '旧值' },
        formVersionId: '7',
        title: '草稿标题',
        updatedAt: 1,
      }),
    );
    const root = mountView();
    await flush();

    const titleInput = root.querySelector<HTMLInputElement>('input');
    expect(titleInput?.value).toBe('草稿标题');
    expect(root.textContent).toContain('已恢复上次填写的本地草稿');

    clickSubmit(root);
    await flush();

    const [payload] = mocks.startOnlineForm.mock.calls[0] as [
      { businessTitle: string; formData: Record<string, unknown> },
    ];
    expect(payload.businessTitle).toBe('草稿标题');
    expect(payload.formData).toEqual({ name: '张三', secret: '旧值' });
    expect(window.localStorage.getItem(DRAFT_KEY)).toBeNull();
  });

  it('草稿表单版本失配时给出旧版本提示，可清空草稿重填', async () => {
    window.localStorage.setItem(
      DRAFT_KEY,
      JSON.stringify({
        formData: { name: '旧版本值' },
        formVersionId: '6',
        title: '旧草稿',
        updatedAt: 1,
      }),
    );
    const root = mountView();
    await flush();

    expect(root.textContent).toContain('草稿基于旧版本表单');
    buttonByText(root, '清空草稿')?.click();
    await flush();

    expect(window.localStorage.getItem(DRAFT_KEY)).toBeNull();
    expect(root.textContent).not.toContain('草稿基于旧版本表单');
    expect(root.querySelector<HTMLInputElement>('input')?.value).toBe(
      '请假申请',
    );
  });

  it('输入变更后防抖写入本地草稿', async () => {
    const root = mountView();
    await flush();

    const input = root.querySelector<HTMLInputElement>('input');
    if (!input) throw new Error('未找到标题输入框');
    input.value = '新草稿标题';
    input.dispatchEvent(new Event('input'));
    await flush();
    expect(window.localStorage.getItem(DRAFT_KEY)).toBeNull();

    await new Promise((resolve) => setTimeout(resolve, 400));
    const stored = JSON.parse(
      window.localStorage.getItem(DRAFT_KEY) ?? '{}',
    ) as { formVersionId?: string; title?: string };
    expect(stored.title).toBe('新草稿标题');
    expect(stored.formVersionId).toBe('7');
  });

  it('缺少流程定义标识时不请求接口', async () => {
    mocks.route.params = { definitionId: '' };
    const root = mountView();
    await flush();

    expect(mocks.startableForm).not.toHaveBeenCalled();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      '缺少流程定义标识',
    );
    mocks.route.params = { definitionId: '9007199254740993' };
  });

  it('离开页面时清理选项缓存', async () => {
    mountView();
    await flush();
    for (const app of mounted.splice(0)) app.unmount();
    expect(mocks.clearOptionCache).toHaveBeenCalled();
  });
});
