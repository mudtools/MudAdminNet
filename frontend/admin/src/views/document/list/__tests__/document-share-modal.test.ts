import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentShareModal from '../document-share-modal.vue';

const mocks = vi.hoisted(() => ({
  documentList: vi.fn(),
  documentPolicy: vi.fn(),
  documentShareCreate: vi.fn(),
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

vi.mock('@/api/document', () => ({
  documentList: mocks.documentList,
  documentPolicy: mocks.documentPolicy,
  documentShareCreate: mocks.documentShareCreate,
}));
vi.mock('@/views/document/shared', () => ({
  buildShareUrl: (code: string) => `/s/${code}`,
  errorMessage: (error: unknown, fallback: string) =>
    error instanceof Error ? error.message : fallback,
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    mocks.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        props: ['confirmDisabled', 'confirmText', 'title', 'width'],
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
  formatDateTime: (value?: string) => value ?? '',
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
    Button: {
      name: 'AntButton',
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
    },
    Form: passthrough('AntForm'),
    FormItem: passthrough('AntFormItem'),
    Input: {
      name: 'AntInput',
      props: ['value'],
      emits: ['update:value'],
      setup: () => () => h('input'),
    },
    InputNumber: {
      name: 'AntInputNumber',
      props: ['max', 'min', 'value'],
      emits: ['update:value'],
      setup: (props: any) => () =>
        h('input', { 'data-max': props.max, 'data-min': props.min }),
    },
    Table: {
      name: 'ShareTable',
      props: ['columns', 'dataSource', 'loading', 'pagination', 'rowSelection'],
      setup(props: any) {
        return () =>
          h(
            'div',
            { class: 'share-table' },
            (props.dataSource ?? []).map((row: any) =>
              h('div', { class: 'share-row' }, row.name),
            ),
          );
      },
    },
    message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  };
});

const shareable = {
  allowedActions: ['view', 'share'],
  categoryId: '1',
  categoryName: '制度',
  code: 'DOC-1',
  contentType: 'application/pdf',
  createTime: '2026-01-01T00:00:00Z',
  fileSize: '1024',
  fileSuffix: 'pdf',
  id: '1',
  knowledgeImports: [],
  name: '员工手册.pdf',
  ownerId: '1',
  status: 'Published',
  tagIds: [],
  tags: [],
  updateTime: '2026-01-01T00:00:00Z',
  version: 1,
} as any;

const viewOnly = {
  ...shareable,
  allowedActions: ['view'],
  id: '2',
  name: '仅可查看.pdf',
} as any;

beforeEach(() => {
  vi.clearAllMocks();
  mocks.modalOptions = null;
  mocks.modalApi.getData.mockReturnValue({});
  mocks.documentPolicy.mockResolvedValue({
    batchOperationMaxCount: 50,
    shareDefaultExpireDays: 7,
    shareMaxExpireDays: 30,
  });
  mocks.documentList.mockResolvedValue({
    rows: [shareable, viewOnly],
    total: 2,
  });
});

describe('文档分享创建弹窗', () => {
  it('预置模式直接进入参数步骤且不查询文档列表', async () => {
    mocks.modalApi.getData.mockReturnValue({ documents: [shareable] });
    const wrapper = mount(DocumentShareModal);

    await mocks.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(mocks.documentList).not.toHaveBeenCalled();
    expect(wrapper.find('.share-table').exists()).toBe(false);
    expect(wrapper.find('input[data-max]').attributes('data-max')).toBe('30');
  });

  it('自选模式只展示可分享文档并跨步骤创建分享', async () => {
    mocks.documentShareCreate.mockResolvedValue({
      id: '1',
      shareCode: 'code1',
    });
    const wrapper = mount(DocumentShareModal);

    await mocks.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(mocks.documentList).toHaveBeenCalledWith(
      expect.objectContaining({ pageNum: 1, status: 'Published' }),
    );
    const table = wrapper.findComponent({ name: 'ShareTable' });
    expect(table.props('dataSource')).toHaveLength(1);
    expect(table.props('dataSource')[0].name).toBe('员工手册.pdf');

    await table.props('rowSelection').onChange(['1'], [shareable]);
    await flushPromises();
    await mocks.modalOptions.onConfirm();
    await flushPromises();
    expect(wrapper.find('.share-table').exists()).toBe(false);

    await mocks.modalOptions.onConfirm();
    await flushPromises();

    expect(mocks.documentShareCreate).toHaveBeenCalledWith(
      expect.objectContaining({ documentId: '1' }),
    );
    expect(wrapper.text()).toContain('/s/code1');
  });

  it('未选择文档时不能进入参数步骤', async () => {
    const wrapper = mount(DocumentShareModal);

    await mocks.modalOptions.onOpenChange(true);
    await flushPromises();
    await mocks.modalOptions.onConfirm();
    await flushPromises();

    expect(wrapper.find('.share-table').exists()).toBe(true);
    expect(mocks.documentShareCreate).not.toHaveBeenCalled();
  });

  it('部分失败时展示成功链接与失败红字', async () => {
    const second = { ...shareable, id: '3', name: '报销制度.pdf' };
    mocks.documentList.mockResolvedValue({
      rows: [shareable, second],
      total: 2,
    });
    mocks.documentShareCreate
      .mockResolvedValueOnce({ id: '1', shareCode: 'code1' })
      .mockRejectedValueOnce(new Error('仅已发布文档可以分享'));
    const wrapper = mount(DocumentShareModal);

    await mocks.modalOptions.onOpenChange(true);
    await flushPromises();

    const table = wrapper.findComponent({ name: 'ShareTable' });
    await table.props('rowSelection').onChange(['1', '3'], [shareable, second]);
    await flushPromises();
    await mocks.modalOptions.onConfirm();
    await flushPromises();
    await mocks.modalOptions.onConfirm();
    await flushPromises();

    expect(wrapper.text()).toContain('/s/code1');
    const failed = wrapper.find('.text-red-500');
    expect(failed.exists()).toBe(true);
    expect(failed.text()).toContain('报销制度.pdf');
    expect(failed.text()).toContain('仅已发布文档可以分享');
  });
});
