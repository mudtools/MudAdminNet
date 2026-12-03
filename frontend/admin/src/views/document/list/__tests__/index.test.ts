import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentList from '../index.vue';

const api = vi.hoisted(() => ({
  documentArchive: vi.fn(),
  documentBatchDownload: vi.fn(),
  documentBatchMove: vi.fn(),
  documentCategoryTree: vi.fn(),
  documentDownload: vi.fn(),
  documentKnowledgeImport: vi.fn(),
  documentList: vi.fn(),
  documentPublish: vi.fn(),
  documentRemove: vi.fn(),
  documentShareCreate: vi.fn(),
  documentTagList: vi.fn(),
  documentUpdate: vi.fn(),
  documentUpload: vi.fn(),
}));

const knowledgeApi = vi.hoisted(() => ({ aiKnowledgeList: vi.fn() }));

vi.mock('@/api/document', () => api);
vi.mock('@/api/ai/knowledge', () => knowledgeApi);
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
vi.mock('@mud/foundation', () => ({
  formatDateTime: (value?: string) => value || '',
}));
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
      props: ['open', 'title'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          props.open ? h('section', slots.default?.()) : null,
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
vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('main', slots.default?.()),
  },
}));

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
  vi.clearAllMocks();
  api.documentCategoryTree.mockResolvedValue([]);
  api.documentList.mockResolvedValue({ rows: [documentRow], total: 1 });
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

  it('导入知识库入口加载可选知识库并展示弹窗', async () => {
    const wrapper = mount(DocumentList);
    await flushPromises();

    await findButton(wrapper, '导入知识库').trigger('click');
    await flushPromises();

    expect(knowledgeApi.aiKnowledgeList).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('目标知识库');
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
});
