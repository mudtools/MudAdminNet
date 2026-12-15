import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import QuotaModal from '../quota-modal.vue';

const api = vi.hoisted(() => ({
  aiQuotaAdd: vi.fn(),
  aiQuotaInfo: vi.fn(),
  aiQuotaUpdate: vi.fn(),
  aiModelList: vi.fn(),
}));
vi.mock('@/api/ai/quota', () => ({
  aiQuotaAdd: api.aiQuotaAdd,
  aiQuotaInfo: api.aiQuotaInfo,
  aiQuotaUpdate: api.aiQuotaUpdate,
}));
vi.mock('@/api/ai/model', () => ({ aiModelList: api.aiModelList }));
vi.mock('@/api/system/user', () => ({ getDeptTree: vi.fn() }));

const modalState = vi.hoisted(() => ({
  api: null as any,
  options: null as any,
}));

vi.mock('@/components', async () => {
  const { h, ref } = await import('vue');
  return {
    DeptTreeSelect: {
      name: 'DeptTreeSelect',
      props: ['api', 'placeholder', 'value'],
      setup: () => () => h('div', { class: 'dept-tree' }),
    },
    useVbenModal: (options: any) => {
      modalState.options = options;
      const isOpen = ref(false);
      const data = ref<Record<string, unknown>>({});
      const api = {
        close: async () => {
          isOpen.value = false;
          options.onClosed?.();
        },
        getData: async () => data.value,
        lock: vi.fn(),
        modalLoading: vi.fn(),
        open: async () => {
          isOpen.value = true;
          await options.onOpenChange?.(true);
        },
        setData: (value: Record<string, unknown>) => {
          data.value = value;
        },
      };
      modalState.api = api;
      const BasicModal = {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup(props: any, { slots }: any) {
          return () =>
            isOpen.value
              ? h('section', { class: 'modal' }, [
                  h('header', { class: 'modal-title' }, props.title),
                  slots.default?.(),
                ])
              : null;
        },
      };
      return [BasicModal, api];
    },
  };
});

vi.mock('@/components/selectors', () => ({
  createUserSelectorSource: () => ({}),
  userSelectorColumns: () => [],
  userSelectorLabels: () => ({}),
  userStatusOptions: () => [],
}));

vi.mock('@/components/global/form', async () => {
  const { defineComponent, h } = await import('vue');
  const stub = (name: string) =>
    defineComponent({
      name,
      setup() {
        return () => h('div', { class: name });
      },
    });
  return {
    FormInputNumber: stub('FormInputNumber'),
    FormSelect: stub('FormSelect'),
    FormTextArea: stub('FormTextArea'),
  };
});

vi.mock('@mud/ui/business/selector', async () => {
  const { h } = await import('vue');
  return {
    SelectorField: {
      name: 'SelectorField',
      props: ['columns', 'placeholder', 'source', 'title', 'modelValue'],
      setup: () => () => h('div', { class: 'selector-field' }),
    },
  };
});

vi.mock('@/utils/popup', () => ({
  useBeforeCloseDiff: () => ({
    markInitialized: vi.fn(),
    onBeforeClose: vi.fn(),
    resetInitialized: vi.fn(),
  }),
}));

const formState = vi.hoisted(() => ({ valid: true }));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Form: {
      name: 'Form',
      setup(_props: unknown, { expose, slots }: any) {
        expose({
          resetFields: vi.fn(),
          validate: () =>
            formState.valid
              ? Promise.resolve()
              : Promise.reject(new Error('校验失败')),
        });
        return () => h('div', { class: 'form' }, slots.default?.());
      },
    },
    FormItem: {
      name: 'FormItem',
      props: ['label', 'name', 'rules'],
      setup(_props: unknown, { slots }: any) {
        return () => h('div', { class: 'form-item' }, slots.default?.());
      },
    },
  };
});

function mountModal() {
  return mount(QuotaModal);
}

beforeEach(() => {
  vi.clearAllMocks();
  formState.valid = true;
  api.aiModelList.mockResolvedValue({ rows: [] });
  api.aiQuotaAdd.mockResolvedValue(undefined);
  api.aiQuotaUpdate.mockResolvedValue(undefined);
  api.aiQuotaInfo.mockResolvedValue({
    dailyCallLimit: 100,
    dailyTokenLimit: 0,
    id: '9',
    modelKey: 'gpt-4o',
    remark: '备注',
    targetId: 3,
    targetType: 'User',
  });
});

describe('额度配置弹窗', () => {
  it('新增按当前维度打开，提交走新增接口', async () => {
    const wrapper = mountModal();
    modalState.api.setData({ targetType: 'Dept' });
    await modalState.api.open();
    await flushPromises();

    expect(wrapper.find('.modal-title').text()).toBe('新增额度配置');
    expect(wrapper.find('.dept-tree').exists()).toBe(true);

    await modalState.options.onConfirm();
    await flushPromises();

    expect(api.aiQuotaAdd).toHaveBeenCalledWith(
      expect.objectContaining({
        dailyCallLimit: 0,
        dailyTokenLimit: 0,
        modelKey: '',
        targetType: 'Dept',
      }),
    );
    expect(api.aiQuotaUpdate).not.toHaveBeenCalled();
  });

  it('编辑回填详情后走修改接口', async () => {
    const wrapper = mountModal();
    modalState.api.setData({ id: '9', targetType: 'User' });
    await modalState.api.open();
    await flushPromises();

    expect(api.aiQuotaInfo).toHaveBeenCalledWith('9');
    expect(wrapper.find('.modal-title').text()).toBe('修改额度配置');

    await modalState.options.onConfirm();
    await flushPromises();

    expect(api.aiQuotaUpdate).toHaveBeenCalledWith(
      expect.objectContaining({
        dailyCallLimit: 100,
        id: '9',
        modelKey: 'gpt-4o',
        remark: '备注',
        targetId: '3',
        targetType: 'User',
      }),
    );
    expect(api.aiQuotaAdd).not.toHaveBeenCalled();
  });

  it('表单校验不通过时不提交', async () => {
    const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});
    formState.valid = false;
    mountModal();
    modalState.api.setData({ targetType: 'User' });
    await modalState.api.open();
    await flushPromises();

    await modalState.options.onConfirm();
    await flushPromises();

    expect(api.aiQuotaAdd).not.toHaveBeenCalled();
    errorSpy.mockRestore();
  });
});
