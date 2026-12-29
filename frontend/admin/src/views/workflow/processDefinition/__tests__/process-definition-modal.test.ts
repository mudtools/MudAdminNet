import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ProcessDefinitionModal from '../process-definition-modal.vue';

const state = vi.hoisted(() => ({
  close: vi.fn(),
  confirm: vi.fn(),
  getData: vi.fn(),
  lock: vi.fn(),
  modalLoading: vi.fn(),
  modalOptions: null as any,
  resetFields: vi.fn(),
  validate: vi.fn(),
}));

const api = vi.hoisted(() => ({
  add: vi.fn(),
  categoryTree: vi.fn(),
  info: vi.fn(),
  update: vi.fn(),
}));

vi.mock('@/api/workflow/category', () => ({
  categoryTree: api.categoryTree,
}));
vi.mock('@/api/workflow/definition', () => ({
  workflowDefinitionAdd: api.add,
  workflowDefinitionInfo: api.info,
  workflowDefinitionUpdate: api.update,
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    state.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        props: ['title', 'description', 'width', 'fullscreenButton'],
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      {
        close: state.close,
        getData: state.getData,
        lock: state.lock,
        modalLoading: state.modalLoading,
      },
    ];
  },
}));
vi.mock('@/components/global/form', async () => {
  const { defineComponent, h } = await import('vue');
  const FormInput = defineComponent({
    name: 'FormInput',
    props: ['disabled', 'maxlength', 'placeholder', 'value'],
    emits: ['update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h('input', {
          disabled: props.disabled,
          value: props.value ?? '',
          onInput: (event: Event) => {
            emit('update:value', (event.target as HTMLInputElement).value);
          },
        });
    },
  });
  const FormTreeSelect = defineComponent({
    name: 'FormTreeSelect',
    props: ['treeData', 'value'],
    emits: ['update:value'],
    setup() {
      return () => h('div', { class: 'tree-select' });
    },
  });
  return { FormInput, FormTreeSelect };
});
vi.mock('@/locales', () => ({
  $t: (key: string) => key,
}));
vi.mock('@/utils', () => ({
  addFullName: vi.fn(),
  getBodyPopupContainer: () => document.body,
}));
vi.mock('@mud/foundation', () => ({
  DictEnum: { WF_FORM_PUBLISH_STATUS: 'wf_form_publish_status' },
  FORM_LABEL_COL: {},
}));
// 字典链路依赖运行时网络，这里只提供发布状态固定选项
vi.mock('@/utils/dict', () => {
  const rows = [
    { label: '未发布', value: 0 },
    { label: '已发布', value: 1 },
    { label: '已失效', value: 9 },
  ];
  return {
    findDictOption: (
      options: Array<{ label: string; value: number }>,
      value: unknown,
    ) =>
      value === undefined || value === null
        ? undefined
        : options.find((item) => item.value === value),
    getDictOptions: (name: string) =>
      name === 'wf_form_publish_status' ? rows : [],
  };
});
vi.mock('antdv-next', async () => {
  const { defineComponent } = await import('vue');
  const passthrough = (name: string, props: string[] = []) =>
    defineComponent({
      name,
      props,
      setup(_: unknown, { slots }: any) {
        return () => slots.default?.();
      },
    });
  return {
    Form: defineComponent({
      name: 'AntForm',
      props: ['labelCol', 'model'],
      setup(_: unknown, { expose, slots }: any) {
        expose({ resetFields: state.resetFields, validate: state.validate });
        return () => slots.default?.();
      },
    }),
    FormItem: passthrough('AntFormItem', ['label', 'name', 'rules']),
    message: { error: vi.fn(), warning: vi.fn() },
  };
});

const addRecord = { category: '100' };

const editRecord = {
  category: '100',
  designRevision: '7',
  flowCode: 'leave',
  flowName: '员工请假流程',
  formBinding: { formId: '11', formVersionId: '22', kind: 'ONLINE' },
  id: '9001',
  isPublish: 0,
  version: '2',
};

beforeEach(() => {
  vi.clearAllMocks();
  state.modalOptions = null;
  state.validate.mockResolvedValue(undefined);
  api.categoryTree.mockResolvedValue([]);
  state.getData.mockReturnValue({});
  (window as any).modal = { confirm: state.confirm };
});

async function openModal(data: Record<string, unknown>) {
  state.getData.mockReturnValue(data);
  const wrapper = mount(ProcessDefinitionModal);
  await state.modalOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

describe('流程定义弹窗', () => {
  it('T1 新增提交只含白名单字段，不携带修订号', async () => {
    const wrapper = await openModal(addRecord);
    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(api.info).not.toHaveBeenCalled();
    expect(api.add).toHaveBeenCalledOnce();
    const payload = api.add.mock.calls.at(0)?.[0];
    expect(payload.category).toBe('100');
    expect(payload).not.toHaveProperty('expectedRevision');
    expect(payload).not.toHaveProperty('formBinding');
    expect(
      wrapper.findComponent({ name: 'FormTreeSelect' }).props('value'),
    ).toBe('100');
  });

  it('T2 编辑提交携带详情修订号，且不回传只读投影', async () => {
    api.info.mockResolvedValue(editRecord);
    await openModal({ id: editRecord.id });
    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(api.info).toHaveBeenCalledWith(editRecord.id);
    expect(api.update).toHaveBeenCalledOnce();
    const payload = api.update.mock.calls.at(0)?.[0];
    expect(payload).toEqual({
      category: '100',
      expectedRevision: '7',
      flowCode: 'leave',
      flowName: '员工请假流程',
      id: '9001',
    });
  });

  it.each([1, 9])(
    'T3 已发布(%i)定义打开即提示并关闭，不发起写请求',
    async (status) => {
      api.info.mockResolvedValue({ ...editRecord, isPublish: status });
      await openModal({ id: editRecord.id });

      expect(state.close).toHaveBeenCalled();
      await state.modalOptions.onConfirm();
      await flushPromises();
      expect(api.update).not.toHaveBeenCalled();
      expect(api.add).not.toHaveBeenCalled();
    },
  );

  it('T4 详情加载失败时复位 loading，且确认不发起写请求', async () => {
    api.info.mockRejectedValue(new Error('加载失败'));
    state.getData.mockReturnValue({ id: editRecord.id });
    const wrapper = mount(ProcessDefinitionModal);

    await state.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(state.modalLoading).toHaveBeenLastCalledWith(false);
    await state.modalOptions.onConfirm();
    await flushPromises();
    expect(api.update).not.toHaveBeenCalled();
    expect(api.add).not.toHaveBeenCalled();
    expect(wrapper.exists()).toBe(true);
  });

  it('T5 校验不通过时不提交', async () => {
    state.validate.mockRejectedValueOnce(new Error('校验失败'));
    await openModal(addRecord);
    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(api.add).not.toHaveBeenCalled();
  });

  it('T6 修改字段后关闭触发未保存确认', async () => {
    const wrapper = await openModal(addRecord);
    await wrapper.find('input').setValue('changed');

    void state.modalOptions.onBeforeClose();
    await flushPromises();

    expect(state.confirm).toHaveBeenCalledOnce();
  });

  it('T7 新增继承左侧选中分类', async () => {
    const wrapper = await openModal({ category: '200' });

    expect(
      wrapper.findComponent({ name: 'FormTreeSelect' }).props('value'),
    ).toBe('200');
  });

  it('T8 编辑态流程编码只读', async () => {
    api.info.mockResolvedValue(editRecord);
    const wrapper = await openModal({ id: editRecord.id });

    const flowCodeInput = wrapper
      .findAllComponents({ name: 'FormInput' })
      .find((item) => item.props('value') === 'leave');
    expect(flowCodeInput?.props('disabled')).toBe(true);
  });

  it('T9 编辑态展示版本与表单绑定摘要', async () => {
    api.info.mockResolvedValue(editRecord);
    const wrapper = await openModal({ id: editRecord.id });

    const modal = wrapper.findComponent({ name: 'BasicModal' });
    expect(modal.props('description')).toContain('V2.0');
    expect(wrapper.text()).toContain(
      'pages.workflow.processDefinition.formBindingOnline',
    );
  });
});
