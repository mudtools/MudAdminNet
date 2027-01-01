import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { useDocumentCategories } from '@/views/document/use-document-categories';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import documentKnowledgeModal from '../document-knowledge-modal.vue';
import DocumentList from '../index.vue';

const api = vi.hoisted(() => ({
  documentArchive: vi.fn(),
  documentBatchDownload: vi.fn(),
  documentBatchKnowledgeImport: vi.fn(),
  documentBatchMove: vi.fn(),
  documentCategoryTree: vi.fn(),
  documentDownload: vi.fn(),
  documentList: vi.fn(),
  documentPolicy: vi.fn(),
  documentPublish: vi.fn(),
  documentRemove: vi.fn(),
  documentShareCreate: vi.fn(),
  documentTagList: vi.fn(),
  documentUpdate: vi.fn(),
  documentUpload: vi.fn(),
}));

const knowledgeApi = vi.hoisted(() => ({ aiKnowledgeList: vi.fn() }));

const modals = vi.hoisted(() => ({
  instances:
    [] as import('../../__tests__/vben-modal-stub').VbenModalInstanceStub[],
}));

const upload = vi.hoisted(() => ({
  modalProps: null as any,
  onSettled: vi.fn(() => () => {}),
  tasks: [] as any[],
}));

vi.mock('@/api/document', () => api);
vi.mock('@/stores', () => ({
  countActiveTasks: (tasks: any[]) =>
    tasks.filter(
      (task) => task.status === 'queued' || task.status === 'uploading',
    ).length,
  DOCUMENT_UPLOAD_SCOPE: 'document-center',
  useDocumentUploadStore: () => ({
    clear: vi.fn(),
    enqueue: vi.fn(),
    onSettled: upload.onSettled,
    retry: vi.fn(),
    tasksOf: () => upload.tasks,
  }),
}));
vi.mock('../document-upload-modal.vue', () => ({
  default: {
    name: 'DocumentUploadModal',
    props: [
      'open',
      'categories',
      'defaultCategoryId',
      'defaultTagIds',
      'tagOptions',
    ],
    setup(props: any) {
      upload.modalProps = props;
      return () => null;
    },
  },
}));
vi.mock('@/api/ai/knowledge', () => knowledgeApi);
// 选择器数据源的 barrel 会带入用户接口，页面测试不关心它，用替身避免拉起 runtime
vi.mock('@/api/system/user', () => ({
  getDeptTree: vi.fn(),
  userList: vi.fn(),
}));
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
vi.mock('@/components/office-preview/index.vue', () => ({
  default: { name: 'OfficePreview', template: '<div />' },
}));
vi.mock('@/views/document/permission/permission-modal.vue', () => ({
  default: { name: 'PermissionModal', template: '<div />' },
}));
vi.mock('@/utils/download', () => ({ downloadFileFromBlob: vi.fn() }));
// 字典链路依赖运行时网络，页面测试只关心调用点，用固定选项替身
vi.mock('@/utils/dict', () => {
  const fixtures: Record<
    string,
    Array<{ label: string; listClass?: string; value: string }>
  > = {
    ai_knowledge_doc_status: [
      { label: '待索引', listClass: 'default', value: 'Pending' },
      { label: '索引中', listClass: 'primary', value: 'Processing' },
      { label: '已索引', listClass: 'success', value: 'Ready' },
      { label: '索引失败', listClass: 'danger', value: 'Failed' },
    ],
  };
  const match = (
    rows: Array<{ label: string; value: string }>,
    value: unknown,
  ) => {
    if (value === undefined || value === null) {
      return undefined;
    }
    const text = String(value);
    return rows.find((item) => String(item.value) === text);
  };
  return {
    dictLabel: (
      rows: Array<{ label: string; value: string }>,
      value?: null | number | string,
    ): string =>
      value === undefined || value === null
        ? ''
        : (match(rows, value)?.label ?? String(value)),
    findDictOption: match,
    getDictOptions: (name: string) => fixtures[name] ?? [],
    isDictLoading: () => false,
  };
});
vi.mock('@mud/foundation', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/foundation')>();
  return {
    ...actual,
    formatDateTime: (value?: string) => value || '',
  };
});
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const Button = {
    props: ['danger', 'disabled', 'loading', 'size', 'type'],
    emits: ['click'],
    setup(props: any, { emit, slots }: any) {
      return () =>
        h(
          'button',
          {
            disabled: props.disabled,
            onClick: () => emit('click'),
          },
          slots.default?.(),
        );
    },
  };
  return {
    Alert: {
      props: ['message', 'type'],
      setup: (props: any) => () => h('div', props.message),
    },
    Button,
    Card: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
    Dropdown: {
      props: ['menu'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          h('div', [
            slots.default?.(),
            ...((props.menu?.items ?? []) as any[]).map((item) =>
              h(
                'button',
                {
                  disabled: item.disabled,
                  onClick: () => props.menu?.onClick?.({ key: item.key }),
                },
                item.label,
              ),
            ),
          ]),
    },
    Checkbox: {
      props: ['checked'],
      emits: ['update:checked'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            checked: props.checked,
            onChange: (event: Event) =>
              emit(
                'update:checked',
                (event.target as HTMLInputElement).checked,
              ),
            type: 'checkbox',
          });
      },
    },
    Empty: {
      props: ['description'],
      setup: (props: any) => () => h('div', props.description),
    },
    Input: {
      props: ['value'],
      emits: ['update:value'],
      setup: () => () => h('input'),
    },
    InputNumber: {
      props: ['value'],
      emits: ['update:value'],
      setup: () => () => h('input'),
    },
    message: { error: vi.fn(), success: vi.fn() },
    Modal: {
      confirm: vi.fn(),
      props: ['open', 'title'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          props.open ? h('section', slots.default?.()) : null,
    },
    Pagination: {
      props: ['current', 'pageSize', 'total'],
      emits: ['change', 'showSizeChange'],
      setup(props: any, { emit }: any) {
        return () =>
          h('div', { class: 'pagination' }, [
            h(
              'button',
              {
                onClick: () =>
                  emit('change', Number(props.current) + 1, props.pageSize),
              },
              '下一页',
            ),
          ]);
      },
    },
    Popover: {
      props: ['trigger'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', [slots.default?.(), slots.content?.()]),
    },
    Skeleton: {
      props: ['active', 'paragraph'],
      setup: () => () => h('div', { class: 'skeleton' }),
    },
    Popconfirm: {
      props: ['title'],
      emits: ['confirm'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h('div', [
            slots.default?.(),
            h(
              'button',
              { onClick: () => emit('confirm') },
              `confirm:${props.title}`,
            ),
          ]);
      },
    },
    Segmented: {
      props: ['modelValue', 'options'],
      emits: ['update:modelValue', 'change'],
      setup: () => () => h('div'),
    },
    Select: {
      props: ['value'],
      emits: ['update:value'],
      setup: () => () => h('div'),
    },
    Space: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
    Spin: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
    Table: { props: ['dataSource'], setup: () => () => h('div') },
    Tag: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('span', slots.default?.()),
    },
    TreeSelect: {
      props: ['value'],
      emits: ['update:value'],
      setup: () => () => h('div'),
    },
  };
});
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

const documentRow = {
  categoryId: '1',
  categoryName: '制度',
  code: 'DOC-1',
  fileSize: '1024',
  fileSuffix: 'pdf',
  id: '9007199254740993',
  name: '文档一',
  ownerId: 'user-1',
  ownerName: '管理员',
  status: 'Published' as const,
  tagIds: [],
  tags: [],
  updateTime: '2026-01-01T00:00:00Z',
  version: 1,
};

beforeEach(() => {
  setActivePinia(createPinia());
  vi.clearAllMocks();
  useDocumentCategories().invalidate();
  modals.instances.length = 0;
  upload.modalProps = null;
  upload.onSettled.mockReset().mockReturnValue(() => {});
  upload.tasks = [];
  api.documentCategoryTree.mockResolvedValue([]);
  api.documentList.mockResolvedValue({ rows: [documentRow], total: 1 });
  api.documentPolicy.mockResolvedValue({
    accessLogRetentionDays: 90,
    allowedExtensions: ['pdf'],
    batchDownloadMaxBytes: '209715200',
    batchOperationMaxCount: 50,
    maxUploadBytes: '104857600',
    recycleRetentionDays: 30,
    shareDefaultExpireDays: 7,
    shareMaxExpireDays: 365,
  });
  api.documentTagList.mockResolvedValue({ rows: [], total: 0 });
  knowledgeApi.aiKnowledgeList.mockResolvedValue({
    rows: [{ id: '77', name: '企业知识库', status: '0' }],
    total: 1,
  });
});

function findButton(wrapper: ReturnType<typeof mount>, text: string) {
  const button = wrapper.findAll('button').find((item) => item.text() === text);
  if (!button) {
    throw new Error(`未找到按钮：${text}`);
  }
  return button;
}

function findModalApi(component: unknown) {
  const instance = modals.instances.find(
    (item) => item.options.connectedComponent === component,
  );
  if (!instance) {
    throw new Error('未找到对应弹窗');
  }
  return instance.api;
}

describe('文档列表批量操作', () => {
  it('未选择文档时禁用批量按钮，选择后启用', async () => {
    const wrapper = mount(DocumentList);
    await flushPromises();

    for (const text of ['批量删除', '批量下载', '批量分享', '批量转移']) {
      expect(findButton(wrapper, text).attributes('disabled')).toBeDefined();
    }

    await wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();

    for (const text of ['批量删除', '批量下载', '批量分享', '批量转移']) {
      expect(findButton(wrapper, text).attributes('disabled')).toBeUndefined();
    }
    expect(wrapper.text()).toContain('已选 1 项');
  });

  it('导入知识库入口携带选中文档打开弹窗', async () => {
    const wrapper = mount(DocumentList);
    await flushPromises();

    await findButton(wrapper, '导入知识库').trigger('click');
    await flushPromises();

    const modalApi = findModalApi(documentKnowledgeModal);
    expect(modalApi.setData).toHaveBeenCalledWith({
      documents: [documentRow],
    });
    expect(modalApi.open).toHaveBeenCalledTimes(1);
  });

  it('卡片展示文档已导入的知识库', async () => {
    api.documentList.mockResolvedValue({
      rows: [
        {
          ...documentRow,
          knowledgeImports: [
            {
              documentId: documentRow.id,
              knowledgeId: '77',
              knowledgeName: '企业知识库',
              status: 'Ready',
            },
          ],
        },
      ],
      total: 1,
    });

    const wrapper = mount(DocumentList);
    await flushPromises();

    expect(wrapper.text()).toContain('知识库 · 企业知识库');
  });

  it('后端 allowedActions 未包含的动作不渲染按钮', async () => {
    api.documentList.mockResolvedValue({
      rows: [{ ...documentRow, allowedActions: ['view'] }],
      total: 1,
    });

    const wrapper = mount(DocumentList);
    await flushPromises();

    const labels = wrapper.findAll('button').map((item) => item.text());
    expect(labels).toContain('预览');
    expect(labels).not.toContain('下载');
    expect(labels).not.toContain('编辑');
  });

  it('卡片翻页不清空已选文档', async () => {
    api.documentList.mockResolvedValue({ rows: [documentRow], total: 24 });

    const wrapper = mount(DocumentList);
    await flushPromises();

    await wrapper.find('input[type="checkbox"]').setValue(true);
    await flushPromises();
    expect(wrapper.text()).toContain('已选 1 项');

    await findButton(wrapper, '下一页').trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('已选 1 项');
  });
});

describe('文档上传入口', () => {
  it('点击上传文档打开上传弹窗并透传分类与默认值', async () => {
    api.documentCategoryTree.mockResolvedValue([
      { children: [], id: '1', name: '制度' },
    ]);
    const wrapper = mount(DocumentList);
    await flushPromises();

    await findButton(wrapper, '上传文档').trigger('click');
    await flushPromises();

    expect(upload.modalProps?.open).toBe(true);
    expect(upload.modalProps?.categories).toHaveLength(1);
    expect(upload.modalProps?.defaultCategoryId).toBe('1');
    expect(upload.modalProps?.defaultTagIds).toEqual([]);
  });

  it('存在排队或上传中任务时按钮展示后台进度且仍可打开弹窗', async () => {
    upload.tasks = [
      { status: 'uploading' },
      { status: 'queued' },
      { status: 'success' },
    ];
    const wrapper = mount(DocumentList);
    await flushPromises();

    const activeButton = findButton(wrapper, '上传中（2）');
    await activeButton.trigger('click');
    await flushPromises();

    expect(upload.modalProps?.open).toBe(true);
  });

  it('批次上传完成后刷新文档列表', async () => {
    mount(DocumentList);
    await flushPromises();

    const calls = upload.onSettled.mock.calls as unknown as any[][];
    const handler = calls.find((call) => call[0] === 'document-center')?.[1] as
      (() => void) | undefined;
    expect(handler).toBeDefined();

    const before = api.documentList.mock.calls.length;
    handler?.();
    await flushPromises();

    expect(api.documentList.mock.calls.length).toBeGreaterThan(before);
  });
});
