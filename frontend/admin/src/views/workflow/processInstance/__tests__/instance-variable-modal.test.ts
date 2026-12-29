import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import InstanceVariableModal from '../instance-variable-modal.vue';

const state = vi.hoisted(() => ({
  canEdit: false,
  instanceId: '9007199254740992',
  modalOptions: null as any,
  resetFields: vi.fn(),
  modalLoading: vi.fn(),
  lock: vi.fn(),
}));

const api = vi.hoisted(() => ({
  instanceVariable: vi.fn(),
  updateFlowVariable: vi.fn(),
}));

vi.mock('@/api/workflow/instance', () => ({
  instanceVariable: api.instanceVariable,
  updateFlowVariable: api.updateFlowVariable,
}));
vi.mock('@/components', () => ({
  JsonPreview: {
    name: 'JsonPreview',
    props: ['data'],
    render: () => null,
  },
  useVbenModal: (options: any) => {
    state.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      {
        getData: () => ({ instanceId: state.instanceId }),
        modalLoading: state.modalLoading,
        lock: state.lock,
      },
    ];
  },
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({
    hasAccessByCodes: (codes: string[]) =>
      codes.includes('workflow:instance:variable') && state.canEdit,
  }),
}));
vi.mock('@/components/global/form', () => ({
  FormInput: { name: 'FormInput', render: () => null },
  FormSelect: { name: 'FormSelect', render: () => null },
}));
vi.mock('@mud/foundation', () => ({
  cn: (...values: string[]) => values.join(' '),
  FORM_LABEL_COL: {},
}));
vi.mock('@/locales', () => ({
  $t: (key: string) => key,
}));
vi.mock('@/utils', () => ({
  cn: (...values: string[]) => values.join(' '),
  getPopupContainer: () => document.body,
}));
vi.mock('antdv-next', () => {
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    Alert: passthrough('AntAlert'),
    Button: passthrough('AntButton'),
    Form: {
      name: 'AntForm',
      setup(_: unknown, { slots, expose }: any) {
        expose({ resetFields: state.resetFields });
        return () => slots.default?.();
      },
    },
    FormItem: passthrough('AntFormItem'),
    Spin: {
      name: 'AntSpin',
      props: ['spinning'],
      setup(_: unknown, { slots }: any) {
        return () => slots.default?.();
      },
    },
    Tag: passthrough('AntTag'),
  };
});

beforeEach(() => {
  vi.clearAllMocks();
  state.canEdit = false;
  state.modalOptions = null;
  api.instanceVariable.mockResolvedValue({
    variable: JSON.stringify({ title: '测试流程', count: 1 }),
  });
});

describe('流程变量弹窗', () => {
  it('仅查询权限时展示变量但不渲染编辑表单，并拒绝修改提交', async () => {
    const wrapper = mount(InstanceVariableModal);
    await state.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(api.instanceVariable).toHaveBeenCalledWith(state.instanceId);
    expect(
      wrapper.findComponent({ name: 'JsonPreview' }).props('data'),
    ).toEqual({
      title: '测试流程',
      count: 1,
    });
    expect(wrapper.findComponent({ name: 'AntForm' }).exists()).toBe(false);
    expect(wrapper.text()).toContain(
      'pages.workflow.processInstance.variableReadonlyHint',
    );

    await (wrapper.vm as any).handleSubmit({
      key: 'title',
      value: '篡改',
      valueType: 'string',
    });
    expect(api.updateFlowVariable).not.toHaveBeenCalled();

    await state.modalOptions.onOpenChange(false);
    expect(
      wrapper.findComponent({ name: 'JsonPreview' }).props('data'),
    ).toEqual({});
  });

  it('加载失败时展示错误并恢复内容加载与弹窗 loading', async () => {
    api.instanceVariable.mockRejectedValueOnce(new Error('加载失败'));
    const wrapper = mount(InstanceVariableModal);

    await state.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(state.modalLoading).toHaveBeenLastCalledWith(false);
    expect(wrapper.findComponent({ name: 'AntSpin' }).props('spinning')).toBe(
      false,
    );
    expect(wrapper.findComponent({ name: 'AntAlert' }).exists()).toBe(true);
  });

  it('有修改权限时渲染表单，关闭时重置表单实例', async () => {
    state.canEdit = true;
    const wrapper = mount(InstanceVariableModal);
    await state.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(wrapper.findComponent({ name: 'AntForm' }).exists()).toBe(true);
    expect(wrapper.text()).not.toContain('当前仅可查看流程变量');

    await state.modalOptions.onOpenChange(false);
    expect(state.resetFields).toHaveBeenCalledOnce();
  });
});
