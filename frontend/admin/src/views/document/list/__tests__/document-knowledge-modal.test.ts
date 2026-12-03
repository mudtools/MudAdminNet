import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentKnowledgeModal from '../document-knowledge-modal.vue';

const mocks = vi.hoisted(() => ({
  aiKnowledgeList: vi.fn(),
  documentKnowledgeImport: vi.fn(),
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
  documentKnowledgeImport: mocks.documentKnowledgeImport,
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
    message: { error: vi.fn(), success: vi.fn() },
    Select: {
      props: ['options', 'value'],
      setup: () => () => h('div'),
    },
  };
});

const document = { id: '9007199254740993', name: '制度汇编' } as any;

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
  mocks.documentKnowledgeImport.mockResolvedValue(undefined);
});

describe('导入知识库弹窗', () => {
  it('打开时加载可选知识库并切换加载态', async () => {
    mount(DocumentKnowledgeModal);
    await mocks.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(mocks.aiKnowledgeList).toHaveBeenCalledWith({
      pageNum: 1,
      pageSize: 200,
    });
    expect(mocks.modalApi.modalLoading).toHaveBeenCalledWith(true);
    expect(mocks.modalApi.modalLoading).toHaveBeenCalledWith(false);
  });

  it('未选择知识库时不提交导入请求', async () => {
    mount(DocumentKnowledgeModal);
    await mocks.modalOptions.onOpenChange(true);
    await flushPromises();

    await mocks.modalOptions.onConfirm();

    expect(mocks.documentKnowledgeImport).not.toHaveBeenCalled();
  });
});
