import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import WorkflowActionDialog from '../WorkflowActionDialog.vue';

const state = vi.hoisted(() => ({
  renderer: {
    getData: vi.fn(() => ({})),
    validate: vi.fn(async () => true),
    waitForUploads: vi.fn(async () => undefined),
  },
}));

vi.mock('antdv-next', async () => {
  const { h: build } = await import('vue');
  return {
    Alert: {
      name: 'AntAlert',
      props: ['message', 'type'],
      setup(props: any) {
        return () => build('div', { class: 'alert' }, props.message);
      },
    },
    Button: {
      name: 'AntButton',
      setup(_: unknown, { attrs, slots }: any) {
        return () => build('button', attrs, slots.default?.());
      },
    },
    Input: { name: 'AntInput', setup: () => () => build('input') },
    Modal: {
      name: 'AntModal',
      props: ['open', 'title'],
      setup(props: any, { slots }: any) {
        return () =>
          props.open ? build('div', [props.title, slots.default?.()]) : null;
      },
    },
    Select: { name: 'AntSelect', setup: () => () => build('div') },
    Space: {
      name: 'AntSpace',
      setup(_: unknown, { slots }: any) {
        return () => build('div', slots.default?.());
      },
    },
    Spin: {
      name: 'AntSpin',
      setup(_: unknown, { slots }: any) {
        return () => build('div', slots.default?.());
      },
    },
    Tag: {
      name: 'AntTag',
      setup(_: unknown, { slots }: any) {
        return () => build('span', slots.default?.());
      },
    },
    TextArea: { name: 'AntTextArea', setup: () => () => build('textarea') },
  };
});
vi.mock('../../start/FormRender.vue', () => ({
  default: {
    name: 'FormRender',
    props: ['content', 'fieldPermissions', 'modelValue', 'disabled'],
    emits: ['change'],
    setup(_: unknown, { expose }: any) {
      expose(state.renderer);
      return () => h('div', { class: 'form-render-stub' });
    },
  },
}));
vi.mock('../WorkflowAttachmentCopy.vue', () => ({
  default: {
    name: 'WorkflowAttachmentCopy',
    props: ['copyUsers', 'files', 'disabled', 'showCopy'],
    setup(_: unknown, { expose }: any) {
      expose({
        fileId: () => undefined,
        flowCopyList: () => undefined,
        isUploading: () => false,
      });
      return () => h('div', { class: 'attachment-stub' });
    },
  },
}));
vi.mock('../WorkflowUserPicker.vue', () => ({
  default: { name: 'WorkflowUserPicker', setup: () => () => null },
}));
vi.mock('@mud/ui/business', async () => {
  const { h } = await import('vue');
  return {
    FormActionBar: {
      name: 'FormActionBar',
      setup(_: unknown, { slots }: any) {
        return () => h('div', slots.default?.());
      },
    },
  };
});

function createTask(overrides: Record<string, unknown> = {}) {
  return {
    buttonList: ['back', 'copy', 'file', 'termination'],
    flowStatus: 'waiting',
    formCustom: 'Y',
    id: 'task-1',
    ...overrides,
  } as any;
}

function mountDialog(
  options: {
    executionForm?: null | Record<string, unknown>;
    formData?: Record<string, unknown>;
    mode?: 'approve' | 'claim' | 'reject' | 'transfer';
    slots?: Record<string, unknown>;
    task?: Record<string, unknown>;
  } = {},
) {
  const context = {
    api: {
      directory: {},
      task: {
        getBackNodes: vi.fn(async () => []),
        getNextNodes: vi.fn(async () => []),
      },
    },
    hasAccess: () => true,
  };
  return mount(WorkflowActionDialog, {
    props: {
      executionForm: options.executionForm ?? null,
      formData: options.formData,
      mode: options.mode ?? 'approve',
      open: true,
      task: createTask(options.task),
    },
    slots: options.slots as any,
    global: {
      provide: { [workflowContextKey]: context },
      stubs: {
        Teleport: true,
      },
    },
  });
}

function footerButton(wrapper: ReturnType<typeof mountDialog>, label: string) {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text().trim() === label);
  if (!button) throw new Error(`未找到按钮：${label}`);
  return button;
}

const formContent = JSON.stringify({
  schemaVersion: 1,
  engine: 'form-create',
  rule: [{ type: 'input', field: 'detail' }],
});

beforeEach(() => {
  vi.clearAllMocks();
  state.renderer.getData.mockReturnValue({});
  state.renderer.validate.mockResolvedValue(true);
  state.renderer.waitForUploads.mockResolvedValue(undefined);
});

describe('WorkflowActionDialog 在线表单编辑', () => {
  it('formCustom=Y 且存在表单内容时渲染可编辑 FormRender 并回填提交数据', async () => {
    state.renderer.getData.mockReturnValue({ detail: '已修改', keep: 1 });
    const wrapper = mountDialog({
      executionForm: {
        form: {
          formContent,
          startContext: {
            fieldPermissions: { keep: 'readonly', secret: 'HIDDEN' },
          },
        },
      },
      formData: { detail: '原值', keep: 1 },
    });
    await flushPromises();

    const renderer = wrapper.findComponent({ name: 'FormRender' });
    expect(renderer.exists()).toBe(true);
    expect(renderer.props('content')).toBe(formContent);
    expect(renderer.props('disabled')).toBe(false);
    expect(renderer.props('modelValue')).toEqual({
      detail: '原值',
      keep: 1,
    });
    expect(renderer.props('fieldPermissions')).toEqual({
      keep: 'readonly',
      secret: 'hidden',
    });

    await footerButton(wrapper, '同意办理').trigger('click');
    await flushPromises();

    expect(state.renderer.waitForUploads).toHaveBeenCalled();
    expect(state.renderer.validate).toHaveBeenCalled();
    expect(wrapper.emitted('submit')?.[0]?.[0]).toMatchObject({
      formData: { detail: '已修改', keep: 1 },
    });
  });

  it('表单校验失败时阻断提交并显示提示', async () => {
    state.renderer.validate.mockResolvedValue(false);
    const wrapper = mountDialog({
      executionForm: {
        fieldPermissions: { secret: 'hidden' },
        form: { formContent },
      },
      formData: { detail: '' },
    });
    await flushPromises();

    await footerButton(wrapper, '同意办理').trigger('click');
    await flushPromises();

    expect(wrapper.emitted('submit')).toBeUndefined();
    expect(wrapper.text()).toContain('请完善表单必填项');
    expect(state.renderer.getData).not.toHaveBeenCalled();
  });

  it('显式 fieldPermissions 优先于表单发起上下文权限', async () => {
    const wrapper = mountDialog({
      executionForm: {
        fieldPermissions: { detail: 'readonly' },
        form: {
          formContent,
          startContext: { fieldPermissions: { secret: 'hidden' } },
        },
      },
    });
    await flushPromises();

    expect(
      wrapper.findComponent({ name: 'FormRender' }).props('fieldPermissions'),
    ).toEqual({ detail: 'readonly' });
  });

  it('form-editor 插槽优先于默认 FormRender', async () => {
    const wrapper = mountDialog({
      executionForm: {
        form: { formContent },
      },
      formData: { detail: '原值' },
      slots: {
        'form-editor': (scope: any) =>
          h('div', { class: 'custom-editor' }, JSON.stringify(scope.formData)),
      },
    });
    await flushPromises();

    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(false);
    expect(wrapper.find('.custom-editor').exists()).toBe(true);
    expect(wrapper.find('.custom-editor').text()).toContain('原值');

    await footerButton(wrapper, '同意办理').trigger('click');
    await flushPromises();

    expect(state.renderer.validate).not.toHaveBeenCalled();
    expect(wrapper.emitted('submit')?.[0]?.[0]).toMatchObject({
      formData: { detail: '原值' },
    });
  });

  it('在线表单内容未加载时给出只读提示且不渲染表单', async () => {
    const wrapper = mountDialog({ executionForm: null });
    await flushPromises();

    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(false);
    expect(wrapper.text()).toContain(
      '当前节点在线表单内容未加载，无法在此修改表单内容。',
    );
  });

  it('非在线表单节点不渲染编辑器也不显示只读提示', async () => {
    const wrapper = mountDialog({
      executionForm: { form: { formContent } },
      task: { formCustom: 'N' },
    });
    await flushPromises();

    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(false);
    expect(wrapper.text()).not.toContain('无法在此修改表单内容');
  });
});
