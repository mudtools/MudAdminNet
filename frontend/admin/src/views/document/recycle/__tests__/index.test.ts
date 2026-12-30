import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { KNOWLEDGE_REFERENCE_ERROR_CODE } from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
import { BusinessException } from '@mud/contracts/http';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import RecyclePage from '../index.vue';

const routerPush = vi.hoisted(() => vi.fn());

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: routerPush }),
}));

const api = vi.hoisted(() => ({
  documentCategoryTree: vi.fn(),
  documentRecycleClear: vi.fn(),
  documentRecycleDownload: vi.fn(),
  documentRecycleList: vi.fn(),
  documentRecyclePolicy: vi.fn(),
  documentRecyclePreview: vi.fn(),
  documentRecyclePurge: vi.fn(),
  documentRecycleRestore: vi.fn(),
}));

const modals = vi.hoisted(() => ({
  instances:
    [] as import('../../__tests__/vben-modal-stub').VbenModalInstanceStub[],
}));

const searchFormProps = vi.hoisted(() => [] as any[]);
const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
}));
const modalError = vi.hoisted(() => vi.fn());

vi.mock('@/api/document', () => api);
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/components/table', async () => {
  const { h: render } = await import('vue');
  return {
    SearchForm: {
      props: ['defaultExpanded', 'fields', 'keyword'],
      setup: (props: any, { slots, expose }: any) => {
        searchFormProps.push(props);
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
vi.mock('@/components/office-preview/index.vue', () => ({
  default: { name: 'OfficePreview', template: '<div />' },
}));
vi.mock('@/utils/download', () => ({ downloadFileFromBlob: vi.fn() }));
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
    message: messageMock,
    Modal: Object.assign(
      {
        props: ['open'],
        setup:
          (props: any, { slots }: any) =>
          () =>
            props.open ? render('section', slots.default?.()) : null,
      },
      { error: modalError },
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
    TreeSelect: {
      props: ['value', 'treeData'],
      setup: () => () => render('div'),
    },
  };
});

const recycleRow = {
  categoryId: '1',
  categoryName: '制度',
  code: 'DOC-9',
  deletedByName: '管理员',
  deletedTime: '2026-05-01T00:00:00Z',
  fileSize: '1024',
  fileSuffix: 'pdf',
  id: '9',
  name: '待删除文档',
  ownerId: 'user-1',
  ownerName: '管理员',
  status: 'Draft' as const,
  tagIds: [],
  tags: [],
  version: 1,
};

beforeEach(() => {
  vi.clearAllMocks();
  useDocumentCategories().invalidate();
  modals.instances.length = 0;
  api.documentCategoryTree.mockResolvedValue([]);
  api.documentRecycleList.mockResolvedValue({ rows: [recycleRow], total: 1 });
  api.documentRecyclePolicy.mockResolvedValue({ recycleRetentionDays: 30 });
  api.documentRecycleRestore.mockResolvedValue(undefined);
  api.documentRecyclePurge.mockResolvedValue(undefined);
  api.documentRecycleClear.mockResolvedValue(0);
});

function findButton(
  wrapper: ReturnType<typeof mount>,
  predicate: (label: string) => boolean,
) {
  const button = wrapper
    .findAll('button')
    .find((item) => predicate(item.text()));
  if (!button) {
    throw new Error('未找到目标按钮');
  }
  return button;
}

describe('文档回收站页', () => {
  it('未选择文档时批量按钮禁用', async () => {
    const wrapper = mount(RecyclePage);
    await flushPromises();

    for (const text of ['批量恢复', '批量彻底删除']) {
      expect(
        findButton(wrapper, (label) => label === text).attributes('disabled'),
      ).toBeDefined();
    }
    expect(wrapper.text()).toContain('管理员');
  });

  it('恢复单个文档调用批量恢复接口', async () => {
    const wrapper = mount(RecyclePage);
    await flushPromises();

    await findButton(wrapper, (label) => label === '恢复').trigger('click');
    await flushPromises();

    expect(api.documentRecycleRestore).toHaveBeenCalledWith(['9']);
  });

  it('彻底删除需要二次确认后调用后端', async () => {
    const wrapper = mount(RecyclePage);
    await flushPromises();

    await findButton(wrapper, (label) =>
      label.startsWith('confirm:彻底删除后不可恢复'),
    ).trigger('click');
    await flushPromises();

    expect(api.documentRecyclePurge).toHaveBeenCalledWith(['9']);
  });

  it('搜索面板默认收起且分类字段常驻', async () => {
    mount(RecyclePage);
    await flushPromises();

    const props = searchFormProps.at(-1);
    expect(props).toBeTruthy();
    expect(props.defaultExpanded).not.toBe(true);
    const category = (props.fields ?? []).find(
      (field: any) => field.name === 'categoryId',
    );
    expect(category?.alwaysVisible).toBe(true);
  });

  it('删除人与删除时间列正常渲染', async () => {
    const wrapper = mount(RecyclePage);
    await flushPromises();

    expect(wrapper.text()).toContain('管理员');
    expect(wrapper.text()).toContain('2026-05-01');
  });

  it('列表加载失败时不重复提示且不崩溃', async () => {
    api.documentRecycleList.mockRejectedValueOnce(new Error('加载失败'));
    mount(RecyclePage);
    await flushPromises();

    // 失败提示由请求层统一给出，页面不得再弹一次
    expect(messageMock.error).not.toHaveBeenCalled();
  });

  it('预览弹窗携带回收站参数与下载权限位', async () => {
    const wrapper = mount(RecyclePage);
    await flushPromises();

    await findButton(wrapper, (label) => label === '预览').trigger('click');
    await flushPromises();

    expect(modals.instances).toHaveLength(1);
    expect(modals.instances.at(0)?.api.setData).toHaveBeenCalledWith({
      canDownload: true,
      document: recycleRow,
      recycled: true,
      titleKey: 'pages.document.recycle.previewTitle',
    });
  });

  it('无下载权限时预览弹窗不带下载入口', async () => {
    vi.doMock('@/components/access', () => ({
      useAccess: () => ({
        hasAccessByCodes: (codes: string[]) =>
          !codes.includes('document:document:download'),
      }),
    }));
    vi.resetModules();
    const { default: PageWithoutDownload } = await import('../index.vue');
    const wrapper = mount(PageWithoutDownload);
    await flushPromises();

    await findButton(wrapper, (label) => label === '预览').trigger('click');
    await flushPromises();

    expect(modals.instances.at(-1)?.api.setData).toHaveBeenCalledWith(
      expect.objectContaining({ canDownload: false }),
    );
    wrapper.unmount();
    vi.doUnmock('@/components/access');
  });

  it('普通清理失败只提示，不错误跳转到知识库', async () => {
    api.documentRecyclePurge.mockRejectedValueOnce(
      new Error('文档仍被知识库引用，请先移除引用'),
    );
    const wrapper = mount(RecyclePage);
    await flushPromises();

    await findButton(wrapper, (label) =>
      label.startsWith('confirm:彻底删除后不可恢复'),
    ).trigger('click');
    await flushPromises();

    expect(messageMock.error).toHaveBeenCalled();
    expect(modalError).not.toHaveBeenCalled();
    expect(routerPush).not.toHaveBeenCalled();
  });

  it('带知识库引用错误码的清理失败提供深链', async () => {
    api.documentRecyclePurge.mockRejectedValueOnce(
      new BusinessException(
        500,
        '文档仍被知识库引用，请先移除知识库导入',
        KNOWLEDGE_REFERENCE_ERROR_CODE,
      ),
    );
    const wrapper = mount(RecyclePage);
    await flushPromises();

    await findButton(wrapper, (label) =>
      label.startsWith('confirm:彻底删除后不可恢复'),
    ).trigger('click');
    await flushPromises();

    expect(modalError).toHaveBeenCalled();
    const options = modalError.mock.calls[0]?.[0] as { onOk?: () => void };
    options.onOk?.();
    expect(routerPush).toHaveBeenCalledWith({ path: '/ai-knowledge/library' });
  });
});
