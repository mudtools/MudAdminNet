import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CategoryPage from '../index.vue';

const api = vi.hoisted(() => ({
  documentCategoryCreate: vi.fn(),
  documentCategoryRemove: vi.fn(),
  documentCategoryTree: vi.fn(),
  documentCategoryUpdate: vi.fn(),
}));

const modals = vi.hoisted(() => ({
  instances:
    [] as import('../../__tests__/vben-modal-stub').VbenModalInstanceStub[],
}));

vi.mock('@/api/document', () => api);
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async () => ({}),
  useTableQuery: (_ref: any, tableRef: any, onCompleted?: () => void) => ({
    query: async () => {
      await tableRef.value?.commitProxy('query');
      onCompleted?.();
    },
    reload: async () => {
      await tableRef.value?.commitProxy('reload');
      onCompleted?.();
    },
  }),
  withDefaultVxeGridOptions: (options: any) => options,
}));
vi.mock('vxe-table', async () => {
  const { VxeGridStub } = await import('../../__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});
vi.mock('@mud/foundation', () => ({
  FORM_LABEL_COL: { span: 6 },
  formatDateTime: (value?: string) => value || '',
}));
vi.mock('@/components', async () => {
  const { createVbenModalStub } =
    await import('../../__tests__/vben-modal-stub');
  return {
    Page: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    },
    useVbenModal: createVbenModalStub(modals.instances),
  };
});
vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  const Button = {
    props: ['danger', 'disabled', 'loading', 'size', 'type'],
    emits: ['click'],
    setup(props: any, { emit, slots }: any) {
      return () =>
        render(
          'button',
          { disabled: props.disabled, onClick: () => emit('click') },
          slots.default?.(),
        );
    },
  };
  return {
    Alert: {
      props: ['message'],
      setup: (props: any) => () => render('div', props.message),
    },
    Button,
    ColorPicker: {
      props: ['value'],
      setup: () => () => render('input'),
    },
    Empty: {
      props: ['description'],
      setup: (props: any) => () => render('div', props.description),
    },
    Popover: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Form: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('form', slots.default?.()),
    },
    FormItem: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Input: {
      props: ['value'],
      setup: () => () => render('input'),
    },
    InputNumber: {
      props: ['value'],
      setup: () => () => render('input'),
    },
    message: { error: vi.fn(), success: vi.fn() },
    Modal: {
      props: ['open'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          props.open ? render('section', slots.default?.()) : null,
    },
    Popconfirm: {
      props: ['title'],
      emits: ['confirm'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          render('div', [
            slots.default?.(),
            render(
              'button',
              { onClick: () => emit('confirm') },
              `confirm:${props.title}`,
            ),
          ]);
      },
    },
    Space: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Spin: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Table: {
      props: ['columns', 'dataSource'],
      setup(props: any, { slots }: any) {
        return () =>
          render(
            'div',
            (props.dataSource ?? []).map((record: any, rowIndex: number) =>
              render(
                'div',
                { class: 'row', 'data-row': rowIndex },
                (props.columns ?? []).map((column: any) =>
                  render('span', slots.bodyCell?.({ column, record }) ?? null),
                ),
              ),
            ),
          );
      },
    },
    Tag: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('em', slots.default?.()),
    },
    TextArea: {
      props: ['value'],
      setup: () => () => render('textarea'),
    },
    TreeSelect: {
      props: ['value', 'treeData'],
      setup: () => () => render('div'),
    },
  };
});

const tree = [
  {
    children: [
      {
        children: [],
        code: 'WORD',
        id: '11',
        isSystem: true,
        name: 'Word',
        parentId: '10',
        sort: 1,
        updateTime: '2026-01-02T00:00:00Z',
        version: 1,
      },
    ],
    code: 'OFFICE',
    id: '10',
    isSystem: true,
    name: '办公文档',
    parentId: '0',
    sort: 1,
    updateTime: '2026-01-01T00:00:00Z',
    version: 1,
  },
  {
    children: [],
    code: 'CUSTOM',
    id: '20',
    isSystem: false,
    name: '自定义分类',
    parentId: '0',
    sort: 2,
    updateTime: '2026-01-03T00:00:00Z',
    version: 3,
  },
];

beforeEach(() => {
  vi.clearAllMocks();
  modals.instances.length = 0;
  api.documentCategoryTree.mockResolvedValue(tree);
});

describe('文档分类管理页', () => {
  it('内置分类只读且展示修改时间', async () => {
    const wrapper = mount(CategoryPage);
    await flushPromises();

    expect(wrapper.findAll('.row')).toHaveLength(2);
    expect(wrapper.text()).toContain('内置');
    expect(wrapper.text()).toContain('只读');
    // 时间统一经 formatDocumentTime 格式化，断言到日期粒度避免绑定展示格式
    expect(wrapper.text()).toContain('2026-01-01');
  });

  it('分类以 children 嵌套树渲染，不再开启扁平转树', async () => {
    const wrapper = mount(CategoryPage);
    await flushPromises();

    const grid = wrapper.findComponent({ name: 'VxeGrid' });
    const treeConfig = (grid.vm as any).$attrs.treeConfig;
    const data = (grid.vm as any).getData();

    expect(treeConfig).toMatchObject({
      children: 'children',
      transform: false,
    });
    expect(data?.[0]?.children).toHaveLength(1);
  });

  it('删除自定义分类调用后端接口', async () => {
    api.documentCategoryRemove.mockResolvedValue(true);
    const wrapper = mount(CategoryPage);
    await flushPromises();

    const confirm = wrapper
      .findAll('button')
      .filter((button) => button.text().startsWith('confirm:确认删除该分类'));
    expect(confirm).toHaveLength(1);
    await confirm[0]?.trigger('click');
    await flushPromises();

    expect(api.documentCategoryRemove).toHaveBeenCalledWith('20');
  });

  it('列表查询失败时清空旧树且不抛出', async () => {
    api.documentCategoryTree.mockRejectedValue(new Error('boom'));
    const wrapper = mount(CategoryPage);
    await flushPromises();

    expect(wrapper.findAll('.row')).toHaveLength(0);
  });
});
