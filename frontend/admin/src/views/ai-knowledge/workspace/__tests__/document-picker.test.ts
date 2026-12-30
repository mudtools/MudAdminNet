import type { DocumentItem } from '@mud/contracts/document';

import { flushPromises, mount } from '@vue/test-utils';

import { toDocumentSelectorItem } from '@/components/selectors';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentPickerModal from '../document-picker-modal.vue';

// 数据源工厂内部会读取权限壳；测试只关心弹窗接线，给一个“有权限”的壳即可
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@mud/core/preferences', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/core/preferences')>();
  return {
    ...actual,
    usePreferences: () => ({ globalEscapeShortcutKey: { value: true } }),
  };
});

const mocks = vi.hoisted(() => ({
  documentBatchKnowledgeImport: vi.fn(),
  documentCategoryTree: vi.fn(),
  documentList: vi.fn(),
  message: { error: vi.fn(), info: vi.fn(), success: vi.fn() },
  modalConfirm: vi.fn(),
  tableProps: null as any,
}));

vi.mock('@/api/document', () => ({
  documentBatchKnowledgeImport: mocks.documentBatchKnowledgeImport,
  documentCategoryTree: mocks.documentCategoryTree,
  documentList: mocks.documentList,
}));
vi.mock('@mud/ui/locales', () => {
  const i18n = { t: (key: string) => key };
  return { useI18n: () => i18n, useMudI18n: () => i18n };
});
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Alert: passthrough('Alert'),
    Button: {
      name: 'Button',
      props: ['disabled', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              class: props.type ? `ant-btn-${props.type}` : undefined,
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          );
      },
    },
    Empty: passthrough('Empty'),
    Input: passthrough('Input'),
    message: mocks.message,
    Modal: Object.assign(
      {
        name: 'Modal',
        props: ['open'],
        emits: ['ok', 'cancel'],
        setup(props: any, { slots }: any) {
          return () =>
            props.open
              ? h('div', { class: 'modal' }, [
                  slots.title?.(),
                  slots.default?.(),
                  h('div', { class: 'modal-footer' }, slots.footer?.()),
                ])
              : null;
        },
      },
      {
        confirm: (options: any) => {
          mocks.modalConfirm(options);
          options.onOk?.();
        },
      },
    ),
    Select: passthrough('Select'),
    Spin: passthrough('Spin'),
    Table: {
      name: 'Table',
      props: ['columns', 'dataSource', 'pagination', 'rowSelection'],
      setup(props: any) {
        mocks.tableProps = props;
        return () =>
          h(
            'div',
            { class: 'table' },
            (props.dataSource ?? []).map((row: any) =>
              h(
                'button',
                {
                  class: 'pick',
                  'data-row-id': String(row.key),
                  onClick: () =>
                    props.rowSelection.onChange([String(row.key)], [row]),
                },
                String(row.key),
              ),
            ),
          );
      },
    },
    Tag: passthrough('Tag'),
    Tooltip: passthrough('Tooltip'),
    Tree: passthrough('Tree'),
    TreeSelect: passthrough('TreeSelect'),
  };
});

function documentRow(overrides: Partial<DocumentItem> = {}): DocumentItem {
  return {
    allowedActions: ['edit'],
    categoryId: '1',
    categoryName: '默认分类',
    code: 'DOC_1',
    contentType: 'text/plain',
    createTime: '2026-11-30T01:00:00Z',
    favorite: false,
    fileSize: '2048',
    fileSuffix: 'txt',
    id: '1',
    knowledgeImports: [],
    name: '制度汇编',
    ownerId: '1',
    ownerName: '管理员',
    status: 'Published',
    tagIds: [],
    tags: [],
    version: 1,
    ...overrides,
  };
}

async function mountAndOpen() {
  const wrapper = mount(DocumentPickerModal, {
    props: { knowledgeId: '77', open: false },
  });
  await wrapper.setProps({ open: true });
  await flushPromises();
  return wrapper;
}

beforeEach(() => {
  vi.clearAllMocks();
  mocks.tableProps = null;
  mocks.documentCategoryTree.mockResolvedValue([
    {
      children: [],
      code: 'DEFAULT',
      id: '1',
      isSystem: true,
      name: '默认分类',
      parentId: '0',
      sort: 0,
      version: 1,
    },
  ]);
  mocks.documentList.mockResolvedValue({
    rows: [
      documentRow(),
      documentRow({
        id: '2',
        knowledgeImports: [
          {
            documentId: '2',
            knowledgeId: '77',
            knowledgeName: '制度库',
            status: 'Ready',
          },
        ],
        name: '已在库',
      }),
      documentRow({ allowedActions: [], id: '3', name: '只读文档' }),
      documentRow({
        id: '9',
        knowledgeImports: [
          {
            documentId: '9',
            knowledgeId: '88',
            knowledgeName: '其他库',
            status: 'Ready',
          },
        ],
        name: '在其他库',
      }),
    ],
    total: 4,
  });
  mocks.documentBatchKnowledgeImport.mockResolvedValue({
    duplicatedDocumentIds: [],
    submittedDocumentIds: ['1'],
  });
});

function firstPickableRow(wrapper: ReturnType<typeof mount>) {
  const button = wrapper.findAll('.pick')[0];
  if (!button) {
    throw new Error('选择器没有渲染可勾选行');
  }
  return button;
}

describe('文档中心选择器', () => {
  it('打开后按默认状态加载文档与分类', async () => {
    await mountAndOpen();

    // 知识库导入场景的状态由前端合成，不下发为服务端筛选条件
    expect(mocks.documentList).toHaveBeenCalledWith({
      categoryId: undefined,
      keyword: undefined,
      pageNum: 1,
      pageSize: 20,
      status: undefined,
    });
    expect(mocks.documentCategoryTree).toHaveBeenCalled();
  });

  it('已在当前库的行优先标记为不可选，其次才是无编辑权限', async () => {
    await mountAndOpen();
    const rows = mocks.tableProps.dataSource as any[];
    const getCheckboxProps = mocks.tableProps.rowSelection.getCheckboxProps;
    const byKey = new Map(rows.map((row) => [row.key, row]));

    expect(getCheckboxProps(byKey.get('1')).disabled).toBe(false);
    expect(getCheckboxProps(byKey.get('2')).disabled).toBe(true);
    expect(getCheckboxProps(byKey.get('3')).disabled).toBe(true);
    // 只导入到其他库的文档仍可选
    expect(getCheckboxProps(byKey.get('9')).disabled).toBe(false);
  });

  it('提交时只发一次批量请求，并按 submitted/duplicated 分别提示', async () => {
    mocks.documentBatchKnowledgeImport.mockResolvedValue({
      duplicatedDocumentIds: ['2'],
      submittedDocumentIds: ['1'],
    });
    const wrapper = await mountAndOpen();
    await firstPickableRow(wrapper).trigger('click');
    await flushPromises();

    await wrapper.find('.modal-footer .ant-btn-primary').trigger('click');
    await flushPromises();

    expect(mocks.documentBatchKnowledgeImport).toHaveBeenCalledTimes(1);
    expect(mocks.documentBatchKnowledgeImport).toHaveBeenCalledWith({
      documentIds: ['1'],
      knowledgeIds: ['77'],
    });
    expect(mocks.message.success).toHaveBeenCalledWith(
      'pages.ai.knowledge.importSubmitted',
    );
    expect(mocks.message.info).toHaveBeenCalledWith(
      'pages.ai.knowledge.importDuplicated',
    );
    expect(wrapper.emitted('changed')).toHaveLength(1);
    expect(wrapper.emitted('update:open')?.at(-1)).toEqual([false]);
  });

  it('含未发布文档时先二次确认，取消则不提交', async () => {
    mocks.modalConfirm.mockImplementation((options: any) =>
      options.onCancel?.(),
    );
    const wrapper = mount(DocumentPickerModal, {
      props: { knowledgeId: '77', open: false },
    });
    mocks.documentList.mockResolvedValue({
      rows: [documentRow({ status: 'Draft' })],
      total: 1,
    });
    await wrapper.setProps({ open: true });
    await flushPromises();
    await firstPickableRow(wrapper).trigger('click');
    await flushPromises();

    await wrapper.find('.modal-footer .ant-btn-primary').trigger('click');
    await flushPromises();

    expect(mocks.modalConfirm).toHaveBeenCalledTimes(1);
    expect(mocks.documentBatchKnowledgeImport).not.toHaveBeenCalled();
  });

  it('跨页选择被保留，达到 100 篇上限后未勾选行禁用', async () => {
    await mountAndOpen();
    expect(mocks.tableProps.rowSelection.preserveSelectedRowKeys).toBe(true);

    const selected = (mocks.tableProps.dataSource as any[]).find(
      (row) => row.key === '1',
    );
    expect(
      mocks.tableProps.rowSelection.getCheckboxProps(selected).disabled,
    ).toBe(false);

    const picked = Array.from({ length: 100 }, (_, index) =>
      toDocumentSelectorItem(documentRow({ id: String(index + 1) }), {}),
    );
    mocks.tableProps.rowSelection.onChange(
      picked.map((item) => item.key),
      picked,
    );
    await flushPromises();

    // 已选的 100 篇仍可取消，未勾选的行因达上限而禁用
    expect(
      mocks.tableProps.rowSelection.getCheckboxProps(picked[0]).disabled,
    ).toBe(false);
    expect(
      mocks.tableProps.rowSelection.getCheckboxProps(
        toDocumentSelectorItem(documentRow({ id: '999' }), {}),
      ).disabled,
    ).toBe(true);
  });

  it('提交失败时透传服务端错误且不关闭弹窗', async () => {
    mocks.documentBatchKnowledgeImport.mockRejectedValue(
      new Error('知识库已停用'),
    );
    const wrapper = await mountAndOpen();
    await firstPickableRow(wrapper).trigger('click');
    await flushPromises();

    await wrapper.find('.modal-footer .ant-btn-primary').trigger('click');
    await flushPromises();

    expect(mocks.message.error).toHaveBeenCalledWith('知识库已停用');
    expect(wrapper.emitted('update:open')).toBeUndefined();
  });
});
