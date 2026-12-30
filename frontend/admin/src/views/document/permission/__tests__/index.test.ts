import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import PermissionPage from '../index.vue';

const api = vi.hoisted(() => ({
  documentCategoryTree: vi.fn(),
  documentPermissionList: vi.fn(),
}));

const modals = vi.hoisted(() => ({
  instances:
    [] as import('../../__tests__/vben-modal-stub').VbenModalInstanceStub[],
}));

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
vi.mock('@/views/document/use-document-categories', () => ({
  useDocumentCategories: () => ({
    categories: { value: [] },
    invalidate: vi.fn(),
    load: vi.fn(async () => []),
  }),
}));
vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async (_ref: unknown, values: unknown) =>
    values ?? {},
  useTableQuery: () => ({ query: vi.fn(), reload: vi.fn() }),
  withDefaultVxeGridOptions: (options: any) => options,
}));
vi.mock('vxe-table', async () => {
  const { VxeGridStub } = await import('../../__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});
vi.mock('../permission-search.vue', () => ({
  default: { name: 'PermissionSearch', template: '<div />' },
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
    Spin: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
  };
});

const documentRow = {
  categoryId: '1',
  code: 'DOC-1',
  contentType: 'application/pdf',
  createTime: '2026-01-01T00:00:00Z',
  fileSize: '1024',
  fileSuffix: 'pdf',
  id: '9007199254740993',
  knowledgeImports: [],
  name: '文档一',
  ownerId: 'user-1',
  ownerName: '管理员',
  status: 'Published',
  tagIds: [],
  tags: [],
  updateTime: '2026-01-02T00:00:00Z',
  version: 1,
};

beforeEach(() => {
  vi.clearAllMocks();
  setActivePinia(createPinia());
  modals.instances.length = 0;
  api.documentPermissionList.mockResolvedValue({
    rows: [documentRow],
    total: 1,
  });
  api.documentCategoryTree.mockResolvedValue([]);
});

function findModalApi() {
  const instance = modals.instances.at(-1);
  if (!instance) {
    throw new Error('未找到权限弹窗');
  }
  return instance.api;
}

describe('文档权限索引页', () => {
  it('渲染列表行并提供设置入口打开弹窗', async () => {
    const wrapper = mount(PermissionPage);
    await flushPromises();

    expect(wrapper.text()).toContain('文档一');
    expect(wrapper.text()).toContain('DOC-1');

    const setButton = wrapper
      .findAll('button')
      .find((item) => item.text() === '设置权限');
    if (setButton) {
      await setButton.trigger('click');
    }

    expect(findModalApi().setData).toHaveBeenCalledWith({
      document: documentRow,
    });
    expect(findModalApi().open).toHaveBeenCalled();
    wrapper.unmount();
  });

  it('无 permission:set 权限时隐藏设置按钮并展示提示', async () => {
    vi.doMock('@/components/access', () => ({
      useAccess: () => ({ hasAccessByCodes: () => false }),
    }));
    vi.resetModules();
    const { default: PageWithoutAccess } = await import('../index.vue');
    const wrapper = mount(PageWithoutAccess);
    await flushPromises();

    const texts = wrapper.findAll('button').map((item) => item.text());
    expect(texts).not.toContain('设置权限');
    expect(
      wrapper.findAll('span.text-muted-foreground.text-xs').length,
    ).toBeGreaterThan(0);
    wrapper.unmount();
    vi.doUnmock('@/components/access');
  });

  it('列表查询失败时清空旧行且不抛出', async () => {
    api.documentPermissionList.mockRejectedValueOnce(new Error('boom'));
    const wrapper = mount(PermissionPage);
    await flushPromises();

    expect(wrapper.text()).not.toContain('文档一');
    wrapper.unmount();
  });
});
