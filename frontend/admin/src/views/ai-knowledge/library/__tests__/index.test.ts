import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import IndexPage from '../index.vue';

const state = vi.hoisted(() => ({
  /** 列表返回；listReject 为 true 时模拟加载失败 */
  listReject: false,
  rows: [] as any[],
  total: 0,
}));

const api = vi.hoisted(() => ({
  aiKnowledgeChangeStatus: vi.fn(),
  aiKnowledgeList: vi.fn(),
  aiKnowledgeRemove: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/components/access', () => ({
  useAccess: () => ({
    hasAccessByCodes: () => true,
  }),
}));

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: vi.fn(async () => ({})),
  useTableQuery: () => ({ query: vi.fn(), reload: vi.fn() }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('vue-router', () => ({ useRouter: () => ({ push: vi.fn() }) }));

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return {
    AppstoreOutlined: icon,
    BarsOutlined: icon,
    PlusOutlined: icon,
    ReloadOutlined: icon,
  };
});

vi.mock('@mud/ui/locales', () => ({
  useMudI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('../knowledge-search.vue', () => ({
  default: {
    name: 'KnowledgeSearchForm',
    setup(_: unknown, { slots }: any) {
      return () => slots.toolbar?.();
    },
  },
}));

vi.mock('../knowledge-card.vue', () => ({
  default: {
    name: 'KnowledgeCard',
    props: ['record', 'statusSaving'],
    setup(props: any) {
      return () => props.record?.name ?? '';
    },
  },
}));

vi.mock('../knowledge-form-drawer.vue', () => ({
  default: { name: 'KnowledgeFormDrawer', setup: () => () => null },
}));

vi.mock('../../components/knowledge-grants-modal.vue', () => ({
  default: { name: 'KnowledgeGrantsModal', setup: () => () => null },
}));

vi.mock('@/components', () => ({
  Page: {
    name: 'Page',
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  },
  useVbenDrawer: () => [
    { name: 'KnowledgeFormDrawerStub', setup: () => () => null },
    { open: vi.fn(), setData: vi.fn() },
  ],
  useVbenModal: () => [
    { name: 'GrantsModalStub', setup: () => () => null },
    { open: vi.fn(), setData: vi.fn() },
  ],
}));

vi.mock('vxe-table', async () => {
  const { h } = await import('vue');
  return {
    VxeGrid: {
      name: 'VxeGrid',
      props: ['columns'],
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: 'grid' }, slots.empty?.());
      },
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  return {
    Button: {
      name: 'Button',
      props: ['disabled', 'icon', 'size', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'btn',
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          );
      },
    },
    Empty: passthrough('Empty'),
    message: {
      error: vi.fn(),
      info: vi.fn(),
      success: vi.fn(),
      warning: vi.fn(),
    },
    Pagination: passthrough('Pagination'),
    Popconfirm: passthrough('Popconfirm'),
    Segmented: passthrough('Segmented'),
    Space: passthrough('Space'),
    Spin: passthrough('Spin'),
    Switch: {
      name: 'Switch',
      props: ['checked', 'disabled'],
      emits: ['change'],
      setup(_: unknown, { emit }: any) {
        return () =>
          h('button', { class: 'switch', onClick: () => emit('change', true) });
      },
    },
    Tag: passthrough('Tag'),
    Tooltip: passthrough('Tooltip'),
  };
});

function mountPage() {
  return mount(IndexPage, { attachTo: document.body });
}

describe('知识库列表主页', () => {
  beforeEach(() => {
    state.listReject = false;
    state.rows = [{ description: null, id: 1, name: '制度库' }];
    state.total = 1;
    api.aiKnowledgeList.mockReset();
    api.aiKnowledgeChangeStatus.mockReset();
    api.aiKnowledgeRemove.mockReset();
    api.aiKnowledgeList.mockImplementation(async () => {
      if (state.listReject) {
        throw new Error('boom');
      }
      return { rows: state.rows, total: state.total };
    });
  });

  it('默认以卡片视图加载且分页大小与表格一致为 20', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.aiKnowledgeList).toHaveBeenCalledWith(
      expect.objectContaining({ pageSize: 20 }),
    );
    expect(wrapper.text()).toContain('制度库');
    wrapper.unmount();
  });

  it('加载失败展示重试占位而不是误报为空', async () => {
    state.listReject = true;
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.text()).toContain('加载失败，请重试');
    expect(wrapper.text()).not.toContain('暂无知识库');
    wrapper.unmount();
  });

  it('筛选后较早的列表响应晚到不覆盖最新结果', async () => {
    let resolveFirst: ((value: any) => void) | undefined;
    api.aiKnowledgeList.mockReset();
    api.aiKnowledgeList
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            resolveFirst = resolve;
          }),
      )
      .mockResolvedValueOnce({
        rows: [{ description: null, id: 2, name: '新结果' }],
        total: 1,
      });
    const wrapper = mountPage();
    await flushPromises();

    wrapper
      .findComponent({ name: 'KnowledgeSearchForm' })
      .vm.$emit('submit', { name: '新' });
    await flushPromises();
    expect(wrapper.text()).toContain('新结果');

    resolveFirst?.({
      rows: [{ description: null, id: 1, name: '旧结果' }],
      total: 1,
    });
    await flushPromises();
    expect(wrapper.text()).toContain('新结果');
    expect(wrapper.text()).not.toContain('旧结果');
    wrapper.unmount();
  });
});
