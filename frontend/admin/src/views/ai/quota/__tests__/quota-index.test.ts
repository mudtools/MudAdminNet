import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import QuotaPage from '../index.vue';

const api = vi.hoisted(() => ({
  aiQuotaPage: vi.fn(),
  aiQuotaRemove: vi.fn(),
}));
vi.mock('@/api/ai/quota', () => api);

const captured = vi.hoisted(() => ({
  options: null as any,
  query: vi.fn(),
  reload: vi.fn(),
}));

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async () => ({}),
  useTableQuery: () => ({
    query: captured.query,
    reload: captured.reload,
    reset: vi.fn(),
  }),
  withDefaultVxeGridOptions: (options: unknown) => {
    captured.options = options;
    return options;
  },
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

const search = vi.hoisted(() => ({ clearTarget: vi.fn() }));

vi.mock('../quota-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'QuotaModal',
      emits: ['reload'],
      setup: () => () => null,
    }),
  };
});

vi.mock('../quota-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'QuotaSearch',
      props: ['targetType'],
      emits: ['reset', 'submit'],
      setup(_props: unknown, { expose, slots }) {
        expose({
          clearTarget: search.clearTarget,
          getValues: () => ({}),
          resetFields: () => {},
        });
        return () =>
          h('div', { class: 'quota-search' }, [
            h('div', { class: 'search-toolbar' }, slots.toolbar?.()),
          ]);
      },
    }),
  };
});

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Page: defineComponent({
      name: 'MockPage',
      setup:
        (_props: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    }),
    useVbenModal: () => [
      defineComponent({
        name: 'QuotaModal',
        setup: () => () => null,
      }),
      { open: vi.fn(), setData: vi.fn() },
    ],
  };
});

vi.mock('@antdv-next/icons', () => ({
  DeleteOutlined: {},
  PlusOutlined: {},
  ReloadOutlined: {},
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_props: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Button: {
      name: 'Button',
      props: ['danger', 'disabled', 'icon', 'size', 'type'],
      emits: ['click'],
      setup(_props: unknown, { emit, slots }: any) {
        return () =>
          h(
            'button',
            { onClick: (event: MouseEvent) => emit('click', event) },
            slots.default?.(),
          );
      },
    },
    Popconfirm: passthrough('Popconfirm'),
    Segmented: {
      name: 'Segmented',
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
                  onClick: () => emit('change', option.value),
                },
                option.label,
              ),
            ),
          );
      },
    },
    Spin: passthrough('Spin'),
    Tag: passthrough('Tag'),
  };
});

function mountPage() {
  return mount(QuotaPage, {
    global: { directives: { access: {} } },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  captured.options = null;
  api.aiQuotaPage.mockResolvedValue({ rows: [], total: 0 });
});

describe('AI 额度管理页', () => {
  it('工具条内聚维度切换与增删刷新，表格落在卡片容器内并铺满高度', async () => {
    const wrapper = mountPage();
    await flushPromises();

    // 标准骨架：搜索区（含工具条）在上、表格在 bg-card 卡片容器内、表格自身铺满剩余高度
    const toolbar = wrapper.find('.quota-search .search-toolbar');
    expect(toolbar.text()).toContain('新增');
    expect(toolbar.text()).toContain('删除');
    expect(toolbar.text()).toContain('刷新');
    expect(
      toolbar.findAll('.segmented button').map((node) => node.text()),
    ).toEqual(['按用户', '按部门']);
    expect(wrapper.find('.bg-card .grid-toolbar').exists()).toBe(true);
    expect(wrapper.find('.grid-toolbar').text()).toContain('额度管理');
    expect(captured.options.height).toBe('auto');
    expect(captured.options.rowConfig).toEqual({ keyField: 'id' });
    expect(
      captured.options.columns.map(
        (column: any) => column.type ?? column.field,
      ),
    ).toEqual([
      'checkbox',
      'seq',
      'targetName',
      'modelKey',
      'dailyCallLimit',
      'dailyTokenLimit',
      'remark',
      'updateTime',
      'action',
    ]);
  });

  it('切换用户/部门维度先清空目标再按第一页查询', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.segmented button[data-scope="Dept"]').trigger('click');
    await flushPromises();

    expect(search.clearTarget).toHaveBeenCalledTimes(1);
    expect(captured.reload).toHaveBeenCalledTimes(1);
  });

  it('无数据时展示统一空态文案', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.text()).toContain('暂无额度配置');
  });
});
