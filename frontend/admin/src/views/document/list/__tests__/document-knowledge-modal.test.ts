import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentKnowledgeModal from '../document-knowledge-modal.vue';

const mocks = vi.hoisted(() => ({
  aiKnowledgeList: vi.fn(),
  documentBatchKnowledgeImport: vi.fn(),
  message: { error: vi.fn(), info: vi.fn(), success: vi.fn() },
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    modalLoading: vi.fn(),
    open: vi.fn(),
    setData: vi.fn(),
  },
  modalOptions: null as any,
}));

vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeList: mocks.aiKnowledgeList,
}));
vi.mock('@/api/document', () => ({
  documentBatchKnowledgeImport: mocks.documentBatchKnowledgeImport,
}));
vi.mock('@/views/document/shared', () => ({
  errorMessage: (_error: unknown, fallback: string) => fallback,
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    mocks.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      mocks.modalApi,
    ];
  },
}));
vi.mock('@mud/foundation', () => ({
  FORM_LABEL_COL: { span: 6 },
}));
vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
  useMudI18n: () => ({ t: (key: string) => key }),
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Form: passthrough('AntForm'),
    FormItem: passthrough('AntFormItem'),
    message: mocks.message,
    Select: {
      name: 'AntSelect',
      props: ['options', 'value'],
      setup: () => () => h('div'),
    },
  };
});

const document = { id: '9007199254740993', name: '制度汇编' } as any;

async function mountAndOpen() {
  const wrapper = mount(DocumentKnowledgeModal);
  await mocks.modalOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

async function selectKnowledge(wrapper: ReturnType<typeof mount>) {
  await wrapper
    .findComponent({ name: 'AntSelect' })
    .vm.$emit('update:value', ['77']);
}

beforeEach(() => {
  vi.clearAllMocks();
  mocks.modalOptions = null;
  mocks.modalApi.getData.mockReturnValue({ documents: [document] });
  mocks.aiKnowledgeList.mockResolvedValue({
    rows: [
      { id: '77', name: '企业知识库', status: '0' },
      { id: '78', name: '停用知识库', status: '1' },
    ],
    total: 2,
  });
  mocks.documentBatchKnowledgeImport.mockResolvedValue({
    duplicatedDocumentIds: [],
    submittedDocumentIds: ['9007199254740993'],
  });
});

describe('导入知识库弹窗', () => {
  it('打开时加载可选知识库并切换加载态', async () => {
    await mountAndOpen();

    expect(mocks.aiKnowledgeList).toHaveBeenCalledWith({
      pageNum: 1,
      pageSize: 50,
    });
    expect(mocks.modalApi.modalLoading).toHaveBeenCalledWith(true);
    expect(mocks.modalApi.modalLoading).toHaveBeenCalledWith(false);
  });

  it('未选择知识库时不提交导入请求', async () => {
    await mountAndOpen();

    await mocks.modalOptions.onConfirm();

    expect(mocks.documentBatchKnowledgeImport).not.toHaveBeenCalled();
  });

  it('一次提交只调用一次批量接口，并按返回口径提示提交与跳过', async () => {
    mocks.modalApi.getData.mockReturnValue({
      documents: [document, { id: '9007199254740994', name: '附件' }],
    });
    mocks.documentBatchKnowledgeImport.mockResolvedValue({
      duplicatedDocumentIds: ['9007199254740994'],
      submittedDocumentIds: ['9007199254740993'],
    });
    const wrapper = await mountAndOpen();
    await selectKnowledge(wrapper);

    await mocks.modalOptions.onConfirm();

    expect(mocks.documentBatchKnowledgeImport).toHaveBeenCalledTimes(1);
    expect(mocks.documentBatchKnowledgeImport).toHaveBeenCalledWith({
      documentIds: ['9007199254740993', '9007199254740994'],
      knowledgeIds: ['77'],
    });
    expect(mocks.message.success).toHaveBeenCalledWith(
      'pages.document.list.knowledgeImportSubmitted',
    );
    expect(mocks.message.info).toHaveBeenCalledWith(
      'pages.document.list.knowledgeImportDuplicated',
    );
    expect(mocks.modalApi.close).toHaveBeenCalled();
  });

  it('批量接口失败时透传错误且不关闭弹窗', async () => {
    mocks.documentBatchKnowledgeImport.mockRejectedValue(new Error('boom'));
    const wrapper = await mountAndOpen();
    await selectKnowledge(wrapper);

    await mocks.modalOptions.onConfirm();

    expect(mocks.message.error).toHaveBeenCalledWith(
      'pages.document.list.knowledgeImportFailed',
    );
    expect(mocks.modalApi.close).not.toHaveBeenCalled();
  });
});
