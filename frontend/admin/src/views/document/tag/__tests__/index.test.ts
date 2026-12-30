import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import TagPage from '../index.vue';

const api = vi.hoisted(() => ({
  documentTagList: vi.fn(),
  documentTagRemove: vi.fn(),
}));

const modals = vi.hoisted(() => ({
  instances:
    [] as import('../../__tests__/vben-modal-stub').VbenModalInstanceStub[],
}));

const tableRefs: any[] = [];
const reloads: any[] = [];

vi.mock('@/api/document', () => api);
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/utils/render', () => ({
  renderDict: (value?: null | string) => value ?? '',
}));
vi.mock('@/views/document/shared', async (importOriginal) => {
  const actual =
    await importOriginal<typeof import('@/views/document/shared')>();
  return {
    ...actual,
    errorMessage: (error: unknown, fallback: string) =>
      error instanceof Error && error.message ? error.message : fallback,
  };
});
vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async (_ref: unknown, values: unknown) =>
    values ?? {},
  useTableQuery: (_searchRef: unknown, tableRef: unknown) => {
    tableRefs.push(tableRef);
    const reload = vi.fn();
    reloads.push(reload);
    return { query: vi.fn(), reload };
  },
  withDefaultVxeGridOptions: (options: any) => options,
}));
vi.mock('vxe-table', async () => {
  const { VxeGridStub } = await import('../../__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});
vi.mock('../tag-search.vue', () => ({
  default: {
    name: 'TagSearch',
    emits: ['reset', 'submit'],
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('div', slots.toolbar?.()),
  },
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
  return {
    Button: {
      props: ['danger', 'disabled', 'loading', 'size', 'type'],
      emits: ['click'],
      setup:
        (props: any, { emit, slots }: any) =>
        () =>
          render(
            'button',
            { disabled: props.disabled, onClick: () => emit('click') },
            slots.default?.(),
          ),
    },
    message: { error: vi.fn(), success: vi.fn() },
    Popconfirm: {
      emits: ['confirm'],
      setup:
        (_: unknown, { emit, slots }: any) =>
        () =>
          render('div', [
            slots.default?.(),
            render(
              'button',
              { class: 'confirm', onClick: () => emit('confirm') },
              'confirm',
            ),
          ]),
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
  };
});

const tagRow = {
  color: '#ff0000',
  createTime: '2026-01-01T00:00:00Z',
  id: '11',
  name: '合同',
  updateTime: '2026-01-02T00:00:00Z',
};

function findButton(wrapper: ReturnType<typeof mount>, text: string) {
  const button = wrapper.findAll('button').find((item) => item.text() === text);
  if (!button) {
    throw new Error(`未找到按钮：${text}`);
  }
  return button;
}

function findModalApi() {
  const instance = modals.instances.at(-1);
  if (!instance) {
    throw new Error('未找到标签弹窗');
  }
  return instance.api;
}

beforeEach(() => {
  vi.clearAllMocks();
  setActivePinia(createPinia());
  modals.instances.length = 0;
  tableRefs.length = 0;
  reloads.length = 0;
  api.documentTagList.mockResolvedValue({ rows: [tagRow], total: 1 });
  api.documentTagRemove.mockResolvedValue(undefined);
});

describe('文档标签页', () => {
  it('关键词去空白后进入查询参数', async () => {
    const wrapper = mount(TagPage);
    await flushPromises();

    const table = tableRefs.at(-1)?.value as any;
    await table?.commitProxy('reload', { keyword: '  合同  ' });
    await flushPromises();

    expect(api.documentTagList).toHaveBeenLastCalledWith({
      keyword: '合同',
      pageNum: 1,
      pageSize: 10,
    });
    wrapper.unmount();
  });

  it('新增按钮打开弹窗且不带初始记录', async () => {
    const wrapper = mount(TagPage);
    await flushPromises();

    await findButton(wrapper, '新增标签').trigger('click');

    expect(findModalApi().setData).toHaveBeenCalledWith({ record: null });
    expect(findModalApi().open).toHaveBeenCalled();
    wrapper.unmount();
  });

  it('编辑按钮回显当前行', async () => {
    const wrapper = mount(TagPage);
    await flushPromises();

    await findButton(wrapper, '编辑').trigger('click');

    expect(findModalApi().setData).toHaveBeenCalledWith({ record: tagRow });
    wrapper.unmount();
  });

  it('删除确认后调用接口并提示', async () => {
    const wrapper = mount(TagPage);
    await flushPromises();

    await wrapper.find('button.confirm').trigger('click');
    await flushPromises();

    expect(api.documentTagRemove).toHaveBeenCalledWith(tagRow.id);
    wrapper.unmount();
  });

  it('列表查询失败时清空旧行且不抛出', async () => {
    api.documentTagList.mockRejectedValueOnce(new Error('boom'));
    const wrapper = mount(TagPage);
    await flushPromises();

    expect(wrapper.text()).not.toContain('合同');
    wrapper.unmount();
  });

  it('无任何标签权限时隐藏新增/编辑/删除入口', async () => {
    vi.doMock('@/components/access', () => ({
      useAccess: () => ({ hasAccessByCodes: () => false }),
    }));
    vi.resetModules();
    const { default: PageWithoutAccess } = await import('../index.vue');
    const wrapper = mount(PageWithoutAccess);
    await flushPromises();

    const texts = wrapper.findAll('button').map((item) => item.text());
    expect(texts).not.toContain('新增标签');
    expect(texts).not.toContain('编辑');
    expect(texts).not.toContain('删除');
    wrapper.unmount();
    vi.doUnmock('@/components/access');
  });
});
