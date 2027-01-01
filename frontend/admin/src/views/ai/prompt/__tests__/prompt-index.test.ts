import type { AiPrompt } from '@/api/ai/prompt/model';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import PromptPage from '../index.vue';

const api = vi.hoisted(() => ({
  aiPromptList: vi.fn(),
  aiPromptRemove: vi.fn(),
}));

const modals = vi.hoisted(() => ({ instances: [] as any[] }));

vi.mock('@/api/ai/prompt', () => api);

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: (_ref: unknown, values: unknown) => values ?? {},
  useTableQuery: () => ({ query: vi.fn(), reload: vi.fn(), reset: vi.fn() }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  const { createVbenModalStub } =
    await import('../../../document/__tests__/vben-modal-stub');
  return {
    Page: defineComponent({
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    }),
    useVbenDrawer: createVbenModalStub(modals.instances),
    useVbenModal: createVbenModalStub(modals.instances),
  };
});

/** 搜索表单只保留 toolbar 插槽，页面筛选逻辑由本用例以外的组件测试覆盖 */
vi.mock('../prompt-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'PromptSearchForm',
      emits: ['reset', 'submit'],
      setup(_: unknown, { expose, slots }: any) {
        expose({ getValues: () => ({}), resetFields: () => undefined });
        return () => h('div', { class: 'search-form' }, slots.toolbar?.());
      },
    }),
  };
});

vi.mock('@/components/global/form', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string) =>
    defineComponent({
      name,
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    });
  return {
    FormInput: passthrough('FormInput'),
    FormTextArea: passthrough('FormTextArea'),
  };
});

vi.mock('@mud/ui/icons', () => ({
  IconifyIcon: {
    name: 'IconifyIcon',
    props: ['icon'],
    setup: () => () => null,
  },
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) =>
    defineComponent({
      name,
      props,
      setup(_: unknown, { slots }: any) {
        return () => h('div', slots.default?.());
      },
    });
  return {
    Button: defineComponent({
      name: 'AntButton',
      props: ['danger', 'disabled', 'icon', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            { disabled: props.disabled, onClick: () => emit('click') },
            slots.default?.(),
          );
      },
    }),
    Card: defineComponent({
      name: 'AntCard',
      props: ['size', 'styles'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'card' }, slots.default?.()),
    }),
    Dropdown: passthrough('AntDropdown', ['menu', 'trigger']),
    Empty: passthrough('AntEmpty', ['description']),
    Modal: { confirm: vi.fn() },
    Pagination: passthrough('AntPagination', [
      'current',
      'pageSize',
      'pageSizeOptions',
      'showTotal',
      'total',
    ]),
    Popconfirm: passthrough('AntPopconfirm', ['placement', 'title']),
    Popover: passthrough('AntPopover', ['trigger']),
    Skeleton: passthrough('AntSkeleton', ['active', 'paragraph']),
    Segmented: defineComponent({
      name: 'AntSegmented',
      props: ['options', 'value'],
      emits: ['change', 'update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              h(
                'button',
                {
                  'data-scope': option.value,
                  onClick: () => {
                    emit('update:value', option.value);
                    emit('change', option.value);
                  },
                },
                option.label,
              ),
            ),
          );
      },
    }),
    Space: passthrough('AntSpace'),
    Spin: passthrough('AntSpin', ['delay', 'size', 'spinning', 'styles']),
    Tag: defineComponent({
      name: 'AntTag',
      props: ['color'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'span',
            { class: 'tag', 'data-color': props.color },
            slots.default?.(),
          );
      },
    }),
    Tooltip: defineComponent({
      name: 'AntTooltip',
      props: ['placement', 'title'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'span',
            { 'data-tooltip': String(props.title ?? '') },
            slots.default?.(),
          );
      },
    }),
  };
});

const assetRow: AiPrompt = {
  content: '你是企业知识库问答助手。',
  id: 1,
  isSlot: false,
  name: '知识库问答助手',
  promptKey: 'rag.answer',
  version: 1,
};

const slotRow: AiPrompt = {
  content: '你是检索查询改写器。',
  id: 2,
  isSlot: true,
  name: '检索查询改写',
  promptKey: 'rag.query.condense',
  version: 1,
};

beforeEach(() => {
  vi.clearAllMocks();
  modals.instances.length = 0;
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: vi.fn(), error: vi.fn() },
  });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  });
});

function mountPage() {
  return mount(PromptPage, {
    global: {
      directives: { access: {} },
      stubs: {
        'action-button': { template: '<button><slot /></button>' },
      },
    },
  });
}

describe('提示词中心资产类别', () => {
  it('默认只查提示词资产，切到平台槽位后只查槽位并隐藏新增入口', async () => {
    api.aiPromptList
      .mockResolvedValueOnce({ rows: [assetRow], total: 1 })
      .mockResolvedValueOnce({ rows: [slotRow], total: 1 });

    const wrapper = mountPage();
    await flushPromises();

    expect(api.aiPromptList).toHaveBeenLastCalledWith(
      expect.objectContaining({ isSlot: false, pageNum: 1 }),
    );
    expect(wrapper.text()).toContain('知识库问答助手');
    expect(wrapper.text()).toContain('新增提示词');
    expect(wrapper.html()).not.toContain('bg-sky-500/10');
    expect(wrapper.html()).not.toContain('aria-hidden="true"');

    await wrapper.find('[data-scope="slot"]').trigger('click');
    await flushPromises();

    expect(api.aiPromptList).toHaveBeenLastCalledWith(
      expect.objectContaining({ isSlot: true, pageNum: 1 }),
    );
    expect(wrapper.text()).toContain('检索查询改写');
    expect(wrapper.text()).not.toContain('新增提示词');
    expect(wrapper.text()).toContain('平台槽位由平台内部调用');
    expect(wrapper.find('[data-color="gold"]').exists()).toBe(true);
    expect(wrapper.html()).not.toContain('bg-amber-500/10');
  });
});
