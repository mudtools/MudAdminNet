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
vi.mock('../components/StartDraftPrompt.vue', () => ({
  default: { name: 'StartDraftPrompt', setup: () => () => null },
}));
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
});
