import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { useDocumentCategories } from '@/views/document/use-document-categories';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import SharePage from '../index.vue';

const api = vi.hoisted(() => ({
  documentCategoryTree: vi.fn(),
  documentShareCancel: vi.fn(),
  documentShareList: vi.fn(),
  documentShareRemove: vi.fn(),
  documentShareRenew: vi.fn(),
}));

const modals = vi.hoisted(() => ({
  instances:
    [] as import('../../__tests__/vben-modal-stub').VbenModalInstanceStub[],
}));

vi.mock('@/api/document', () => api);
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/components/table', async () => {
  const { h: render } = await import('vue');
  return {
    SearchForm: {
      setup: (_: unknown, { slots, expose }: any) => {
        expose({ getValues: () => ({}), resetFields: () => {} });
        return () => render('div', slots.toolbar?.());
      },
    },
  };
});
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
    Empty: {
      props: ['description'],
      setup: (props: any) => () => render('div', props.description),
    },
    Input: {
      props: ['value'],
      setup: () => () => render('input'),
    },
    message: { error: vi.fn(), success: vi.fn() },
    Checkbox: {
      props: ['checked'],
      emits: ['update:checked'],
      setup: () => () => render('label'),
    },
    InputNumber: {
      props: ['value'],
      emits: ['update:value'],
      setup: () => () => render('input'),
    },
    Modal: Object.assign(
      {
        props: ['open', 'title'],
        emits: ['ok', 'update:open'],
        setup:
          (_props: any, { slots }: any) =>
          () =>
            render('div', slots.default?.()),
      },
      { success: vi.fn() },
    ),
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
    Select: {
      props: ['value', 'options'],
      setup: () => () => render('div'),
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
    TreeSelect: {
      props: ['value', 'treeData'],
      setup: () => () => render('div'),
    },
  };
});

const activeShare = {
  categoryId: '1',
  categoryName: '制度',
  createByName: '管理员',
  createTime: '2026-01-01T00:00:00Z',
  documentId: '10',
  documentName: '员工手册',
  expireTime: '2099-01-01T00:00:00Z',
  hasPassword: true,
  id: '5',
  isCancelled: false,
  isExhausted: false,
  isExpired: false,
  shareCode: 'abcdefghijklmnopqrstuv',
  version: 7,
  visitCount: '2',
};

beforeEach(() => {
  vi.clearAllMocks();
  useDocumentCategories().invalidate();
  modals.instances.length = 0;
  api.documentCategoryTree.mockResolvedValue([]);
  api.documentShareList.mockResolvedValue({ rows: [activeShare], total: 1 });
});

describe('文档分享管理页', () => {
  it('分享码脱敏展示且有效期按状态列计算', async () => {
    const wrapper = mount(SharePage);
    await flushPromises();

    expect(wrapper.text()).toContain('abcd****stuv');
    expect(wrapper.text()).not.toContain('abcdefghijklmnopqrstuv');
    expect(wrapper.text()).toContain('有效');
    expect(wrapper.text()).toContain('已设置');
    expect(wrapper.text()).toContain('2');
  });

  it('已过期分享不展示取消入口', async () => {
    api.documentShareList.mockResolvedValue({
      rows: [{ ...activeShare, expireTime: '2000-01-01T00:00:00Z' }],
      total: 1,
    });
    const wrapper = mount(SharePage);
    await flushPromises();

    expect(wrapper.text()).toContain('已过期');
    expect(
      wrapper
        .findAll('button')
        .some((button) => button.text().startsWith('confirm:取消后匿名链接')),
    ).toBe(false);
  });

  it('取消分享携带版本号调用后端', async () => {
    api.documentShareCancel.mockResolvedValue(undefined);
    const wrapper = mount(SharePage);
    await flushPromises();

    const confirm = wrapper
      .findAll('button')
      .find((button) => button.text().startsWith('confirm:取消后匿名链接'));
    expect(confirm).toBeDefined();
    await confirm?.trigger('click');
    await flushPromises();

    expect(api.documentShareCancel).toHaveBeenCalledWith('5', 7);
    expect(api.documentShareList).toHaveBeenCalledTimes(2);
  });
});
