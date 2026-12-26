/* eslint-disable vue/one-component-per-file -- 用例使用多个轻量桩组件 */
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
const moreMenu = vi.hoisted(() => ({ items: [] as any[] }));

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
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

vi.mock('../quota-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'QuotaSearch',
      props: {
        subjectType: { default: 'User', type: String },
      },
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

// 弹窗内部依赖表单控件与业务端口，本用例只关心页面装配，统一替换为空壳
vi.mock('../quota-assignment-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'QuotaAssignmentModal',
      emits: ['reload'],
      setup: () => () => null,
    }),
  };
});

vi.mock('../quota-batch-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'QuotaBatchModal',
      emits: ['reload'],
      setup: () => () => null,
    }),
  };
});

vi.mock('../quota-policy-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'QuotaPolicyModal',
      emits: ['reload'],
      setup: () => () => null,
    }),
  };
});

vi.mock('../quota-effective-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'QuotaEffectiveModal',
      emits: ['reload'],
      setup: () => () => null,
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
        name: 'QuotaModalStub',
        emits: ['reload'],
        setup: () => () => null,
      }),
      { close: vi.fn(), open: vi.fn(), setData: vi.fn() },
    ],
  };
});

vi.mock('@antdv-next/icons', () => ({
  AimOutlined: {},
  ApartmentOutlined: {},
  DeleteOutlined: {},
  GlobalOutlined: {},
  MoreOutlined: {},
  PlusOutlined: {},
  ReloadOutlined: {},
  SettingOutlined: {},
  SnippetsOutlined: {},
  TeamOutlined: {},
  UserOutlined: {},
}));

// 字典链路依赖运行时网络；主体维度标签由后端字典下发，这里按种子文案替身
const dictOptions = vi.hoisted(() => ({
  ai_quota_subject_type: [
    { label: '用户直配', value: 'User' },
    { label: '部门额度', value: 'Dept' },
    { label: '角色额度', value: 'Role' },
    { label: '全局默认', value: 'Global' },
  ],
}));
vi.mock('@/utils/dict', () => {
  const find = (
    options: { label: string; value: string }[],
    value?: null | number | string,
  ) =>
    value === undefined || value === null
      ? undefined
      : options.find((item) => String(item.value) === String(value));
  return {
    getDictOptions: (name: string) =>
      (dictOptions as Record<string, { label: string; value: string }[]>)[
        name
      ] ?? [],
    findDictOption: find,
    dictLabel: (
      options: { label: string; value: string }[],
      value?: null | number | string,
    ) => find(options, value)?.label ?? String(value ?? ''),
  };
});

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
    Dropdown: {
      name: 'Dropdown',
      props: ['menu'],
      setup(props: any, { slots }: any) {
        moreMenu.items = props.menu?.items ?? [];
        return () => h('div', { class: 'dropdown' }, slots.default?.());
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
  moreMenu.items = [];
  api.aiQuotaPage.mockResolvedValue({ rows: [], total: 0 });
});

describe('AI 额度管理页', () => {
  it('工具条内聚四个主体维度与策略/批量/试算入口，表格落在卡片容器内', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const toolbar = wrapper.find('.quota-search .search-toolbar');
    expect(toolbar.text()).toContain('新增');
    expect(toolbar.text()).toContain('批量绑定');
    expect(toolbar.text()).toContain('额度策略管理');
    expect(toolbar.text()).toContain('更多');
    expect(moreMenu.items.map((item: any) => item.label)).toEqual([
      '额度试算',
      '删除',
      '清理失效绑定',
      '刷新',
    ]);
    expect(
      moreMenu.items.find((item: any) => item.key === 'delete').disabled,
    ).toBe(true);
    expect(
      moreMenu.items.find((item: any) => item.key === 'cleanup').disabled,
    ).toBe(false);
    expect(
      toolbar.findAll('.segmented button').map((node) => node.text()),
    ).toEqual(['用户直配', '部门额度', '角色额度', '全局默认']);
    const segmentedOptions = wrapper
      .findComponent({ name: 'Segmented' })
      .props('options') as Array<{ icon?: unknown }>;
    expect(segmentedOptions).toHaveLength(4);
    expect(segmentedOptions.every((option) => Boolean(option.icon))).toBe(true);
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
      'subjectName',
      'policyName',
      'modelKey',
      'dailyCallLimit',
      'dailyTokenLimit',
      'remark',
      'updateTime',
      'action',
    ]);
  });

  it('切换主体维度先清空主体再按第一页查询', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.segmented button[data-scope="Role"]').trigger('click');
    await flushPromises();

    expect(search.clearTarget).toHaveBeenCalledTimes(1);
    expect(captured.reload).toHaveBeenCalledTimes(1);
  });

  it('无数据时展示统一空态文案', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.text()).toContain('暂无额度绑定');
  });
});
