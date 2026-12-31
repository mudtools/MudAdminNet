import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import OnlineStartView from '../OnlineStartView.vue';

const state = vi.hoisted(() => ({
  attachments: {
    fileId: vi.fn(() => undefined),
    flowCopyList: vi.fn(() => undefined),
  },
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  renderer: {
    getData: vi.fn(() => ({ amount: 100 })),
    reset: vi.fn(),
    validate: vi.fn(async () => true),
    waitForUploads: vi.fn(async () => undefined),
  },
}));

const api = vi.hoisted(() => ({
  list: vi.fn(),
  loadOnlineForm: vi.fn(),
  startOnline: vi.fn(),
}));

vi.mock('../FormRender.vue', () => ({
  default: {
    name: 'FormRender',
    props: ['content', 'fieldPermissions', 'modelValue'],
    emits: ['change'],
    setup(_: unknown, { expose }: any) {
      expose(state.renderer);
      return () => null;
    },
  },
}));
vi.mock('../../task/WorkflowAttachmentCopy.vue', () => ({
  default: {
    name: 'WorkflowAttachmentCopy',
    props: ['copyUsers', 'files', 'disabled', 'showCopy'],
    emits: ['update:copyUsers', 'update:files', 'validationError'],
    setup(_: unknown, { expose }: any) {
      expose(state.attachments);
      return () => null;
    },
  },
}));
vi.mock('../components/StartDraftPrompt.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'StartDraftPrompt',
      props: ['open', 'mode', 'stale', 'title', 'updatedAt'],
      emits: ['continue', 'discard', 'update:open'],
      setup(props: any, { emit }: any) {
        return () =>
          props.open
            ? h(
                'div',
                {
                  class: 'draft-prompt',
                  'data-mode': props.mode,
                  'data-stale': String(props.stale),
                },
                [
                  h(
                    'button',
                    {
                      class: 'draft-continue',
                      onClick: () => emit('continue'),
                    },
                    'continue',
                  ),
                  h(
                    'button',
                    {
                      class: 'draft-discard',
                      onClick: () => emit('discard'),
                    },
                    'discard',
                  ),
                ],
              )
            : null;
      },
    },
  };
});
vi.mock('../components/StartFlowPreview.vue', () => ({
  default: { name: 'StartFlowPreview', setup: () => () => null },
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(props: any, { slots }: any) {
      return () =>
        h('div', [
          props.message,
          props.title,
          props.subTitle,
          props.description,
          slots.default?.(),
          slots.extra?.(),
        ]);
    },
  });
  return {
    Alert: passthrough('AntAlert', ['message', 'type']),
    Button: {
      name: 'AntButton',
      setup(_: unknown, { slots }: any) {
        return () => h('button', slots.default?.());
      },
    },
    Input: {
      name: 'AntInput',
      props: ['value', 'placeholder'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            value: props.value,
            placeholder: props.placeholder,
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
          });
      },
    },
    Result: passthrough('AntResult', ['title', 'subTitle', 'status']),
    Spin: passthrough('AntSpin'),
    Tag: passthrough('AntTag'),
    message: state.message,
  };
});

const definition = {
  categoryName: '财务',
  definitionId: '9007199254740992',
  flowCode: 'expense_flow',
  flowName: '费用报销流程',
  formId: '9007199254740993',
  formName: '费用报销单',
  formType: 0,
  version: 'V1',
};

function mountView(definitionId = definition.definitionId) {
  return mount(OnlineStartView, {
    props: { definitionId, showHeading: false },
    global: {
      provide: {
        [workflowContextKey as symbol]: {
          api: { start: api, task: {} },
          hasAccess: () => true,
          namespace: 'workflow-test',
        },
      },
    },
  });
}

function buttonByText(wrapper: ReturnType<typeof mountView>, text: string) {
  return wrapper
    .findAll('button')
    .find((button) => button.text().includes(text));
}

beforeEach(() => {
  vi.clearAllMocks();
  localStorage.clear();
  state.renderer.getData.mockReturnValue({ amount: 100 });
  state.renderer.validate.mockResolvedValue(true);
  api.list.mockResolvedValue([definition]);
  api.loadOnlineForm.mockResolvedValue({
    form: {
      formContent: '{}',
      formName: '费用报销单',
      startContext: {
        designRevision: '7',
        formVersionId: '9007199254740998',
      },
    },
  });
  api.startOnline.mockResolvedValue({ instanceId: '7000000000000000001' });
});

describe('在线表单发起独立页', () => {
  it('按 definitionId 加载定义与表单详情', async () => {
    const wrapper = mountView();
    await flushPromises();

    expect(api.list).toHaveBeenCalledTimes(1);
    expect(api.loadOnlineForm).toHaveBeenCalledWith(definition.definitionId);
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(true);
  });

  it('提交携带详情修订号与表单数据，成功后展示实例号', async () => {
    const wrapper = mountView();
    await flushPromises();

    await buttonByText(wrapper, '发起')?.trigger('click');
    await flushPromises();

    expect(state.renderer.waitForUploads).toHaveBeenCalledOnce();
    expect(state.renderer.validate).toHaveBeenCalledOnce();
    expect(api.startOnline).toHaveBeenCalledWith(
      {
        businessTitle: expect.stringContaining('费用报销流程'),
        definitionId: definition.definitionId,
        expectedRevision: '7',
        formData: { amount: 100 },
      },
      {
        idempotencyKey: expect.stringMatching(
          /^mud-workflow:start:9007199254740992:.+$/,
        ),
      },
    );
    expect(wrapper.text()).toContain('发起成功');
    expect(wrapper.text()).toContain('7000000000000000001');
  });

  it('列表找不到该流程时展示错误提示', async () => {
    api.list.mockResolvedValue([]);
    const wrapper = mountView();
    await flushPromises();

    expect(wrapper.text()).toContain('未找到该可发起流程');
    expect(api.loadOnlineForm).not.toHaveBeenCalled();
  });

  it('切换 definitionId 时旧加载响应不覆盖新流程', async () => {
    let resolveFirst!: (items: unknown[]) => void;
    const first = new Promise<unknown[]>((resolve) => {
      resolveFirst = resolve;
    });
    const second = {
      ...definition,
      definitionId: '9007199254740994',
      flowName: '采购申请',
    };
    api.list
      .mockReturnValueOnce(first)
      .mockReturnValueOnce(Promise.resolve([second]));
    const wrapper = mountView();
    await wrapper.setProps({ definitionId: second.definitionId });
    await flushPromises();

    expect(api.loadOnlineForm).toHaveBeenCalledWith(second.definitionId);
    expect(wrapper.text()).toContain('采购申请');

    resolveFirst([definition]);
    await flushPromises();
    expect(wrapper.text()).toContain('采购申请');
    expect(wrapper.text()).not.toContain('费用报销流程');
  });

  it('加载期间切换 definitionId 使在途提交结果失效', async () => {
    let resolveStart!: (value: { instanceId: string }) => void;
    api.startOnline.mockReturnValueOnce(
      new Promise((resolve) => {
        resolveStart = resolve;
      }),
    );
    const wrapper = mountView();
    await flushPromises();
    await buttonByText(wrapper, '发起')?.trigger('click');
    await flushPromises();

    const other = {
      ...definition,
      definitionId: '9007199254740994',
      flowName: '采购申请',
    };
    api.list.mockResolvedValue([other]);
    await wrapper.setProps({ definitionId: other.definitionId });
    await flushPromises();

    resolveStart({ instanceId: '7000000000000000009' });
    await flushPromises();

    expect(wrapper.text()).not.toContain('发起成功');
    expect(wrapper.text()).not.toContain('7000000000000000009');
  });

  it('本地草稿可恢复标题与表单初始值', async () => {
    localStorage.setItem(
      'workflow-test:start:draft:9007199254740992:9007199254740993',
      JSON.stringify({
        formData: { amount: 888 },
        formVersionId: '9007199254740998',
        title: '草稿标题',
        updatedAt: 1,
      }),
    );
    const wrapper = mountView();
    await flushPromises();

    const prompt = wrapper.find('.draft-prompt');
    expect(prompt.exists()).toBe(true);
    expect(prompt.attributes('data-stale')).toBe('false');
    await wrapper.find('.draft-continue').trigger('click');

    expect((wrapper.find('input').element as HTMLInputElement).value).toBe(
      '草稿标题',
    );
    expect(
      wrapper.findComponent({ name: 'FormRender' }).props('modelValue'),
    ).toEqual({ amount: 888 });
    expect(wrapper.text()).toContain('已恢复本地草稿');
  });

  it('版本失配草稿先确认再恢复，删除草稿会清理本地存储', async () => {
    const key = 'workflow-test:start:draft:9007199254740992:9007199254740993';
    localStorage.setItem(
      key,
      JSON.stringify({
        formData: { amount: 1 },
        formVersionId: 'old-version',
        title: '旧草稿',
        updatedAt: 1,
      }),
    );
    const wrapper = mountView();
    await flushPromises();

    expect(wrapper.find('.draft-prompt').attributes('data-stale')).toBe('true');
    await wrapper.find('.draft-continue').trigger('click');
    expect(wrapper.find('.draft-prompt').attributes('data-mode')).toBe(
      'confirm',
    );
    await wrapper.find('.draft-continue').trigger('click');
    expect(wrapper.find('.draft-prompt').exists()).toBe(false);
    expect(wrapper.text()).toContain('已恢复本地草稿');
  });

  it('提交成功后切换 definitionId 会清除上一流程的成功态', async () => {
    const wrapper = mountView();
    await flushPromises();
    await buttonByText(wrapper, '发起')?.trigger('click');
    await flushPromises();
    expect(wrapper.text()).toContain('发起成功');

    const other = {
      ...definition,
      definitionId: '9007199254740994',
      flowName: '采购申请',
    };
    api.list.mockResolvedValue([other]);
    await wrapper.setProps({ definitionId: other.definitionId });
    await flushPromises();

    expect(wrapper.text()).not.toContain('发起成功');
    expect(wrapper.text()).toContain('采购申请');
  });

  it('缺少 definitionId 时给出明确错误且不请求列表', async () => {
    const wrapper = mountView('');
    await flushPromises();

    expect(api.list).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('缺少流程定义标识');
  });

  it('删除草稿清理本地存储并恢复默认标题', async () => {
    const key = 'workflow-test:start:draft:9007199254740992:9007199254740993';
    localStorage.setItem(
      key,
      JSON.stringify({
        formData: { amount: 1 },
        formVersionId: '9007199254740998',
        title: '待删草稿',
        updatedAt: 1,
      }),
    );
    const wrapper = mountView();
    await flushPromises();
    expect(wrapper.find('.draft-prompt').exists()).toBe(true);

    await wrapper.find('.draft-discard').trigger('click');
    await flushPromises();

    expect(localStorage.getItem(key)).toBeNull();
    expect(wrapper.find('.draft-prompt').exists()).toBe(false);
    expect((wrapper.find('input').element as HTMLInputElement).value).toContain(
      '费用报销流程',
    );
  });
});
