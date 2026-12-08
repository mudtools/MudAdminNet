import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { cacheItems, clearSelectorCache } from '@mud/selectors';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentShareModal from '../document-share-modal.vue';

const mocks = vi.hoisted(() => ({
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
vi.mock('@/components/selectors', () => ({
  createDocumentSelectorSource: () => ({
    id: 'test-document:share',
    resolve: async () => [],
    search: async () => ({ rows: [], total: 0 }),
  }),
  documentSelectorColumns: () => [],
  documentStateLabels: () => ({ noPermission: '无操作权限' }),
  documentStatusOptions: () => [{ label: '已发布', value: 'Published' }],
  toDocumentSelectorItem: (row: any) => ({
    key: String(row.id),
    label: row.name,
    raw: row,
  }),
}));
vi.mock('@mud/ui/business/selector', () => ({
  SelectorField: {
    name: 'SelectorField',
    props: [
      'columns',
      'defaultStatus',
      'maxSelect',
      'mode',
      'modelValue',
      'placeholder',
      'source',
      'statusLabels',
      'statusOptions',
      'title',
    ],
    emits: ['update:modelValue'],
    setup: () => () => h('div', { class: 'selector-field' }),
  },
}));
vi.mock('@mud/foundation', () => ({
  FORM_LABEL_COL: { span: 6 },
}));
vi.mock('antdv-next', async () => {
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
            { disabled: props.disabled, onClick: () => emit('click') },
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

// 真实的选择器内核：模拟“在候选列表里勾中”时写入会话缓存的行为
const SOURCE_ID = 'test-document:share';
function seed(rows: any[]) {
  cacheItems(
    SOURCE_ID,
    rows.map((row) => ({ key: String(row.id), label: row.name, raw: row })),
  );
}

async function open(data: Record<string, unknown> = {}) {
  mocks.modalApi.getData.mockReturnValue(data);
  const wrapper = mount(DocumentShareModal);
  await mocks.modalOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

function field(wrapper: ReturnType<typeof mount>) {
  return wrapper.findComponent({ name: 'SelectorField' });
}

beforeEach(() => {
  vi.clearAllMocks();
  clearSelectorCache();
  mocks.modalOptions = null;
  mocks.modalApi.getData.mockReturnValue({});
  mocks.documentPolicy.mockResolvedValue({
    batchOperationMaxCount: 50,
    shareDefaultExpireDays: 7,
    shareMaxExpireDays: 30,
  });
});

describe('文档分享创建弹窗', () => {
  it('预置文档直接回填到选择字段，不再自建候选表格', async () => {
    const wrapper = await open({ documents: [shareable] });

    expect(field(wrapper).props('modelValue')).toEqual(['1']);
    expect(field(wrapper).props('mode')).toBe('multiple');
    // 上限取策略值，与提交前的批次校验保持一致
    expect(field(wrapper).props('maxSelect')).toBe(50);
    expect(wrapper.find('input[data-max]').attributes('data-max')).toBe('30');
  });

  it('自选文档后一次创建分享并展示链接', async () => {
    mocks.documentShareCreate.mockResolvedValue({
      id: '1',
      shareCode: 'code1',
    });
    const wrapper = await open();

    expect(field(wrapper).props('modelValue')).toEqual([]);
    seed([shareable]);
    field(wrapper).vm.$emit('update:modelValue', ['1']);
    await flushPromises();

    await mocks.modalOptions.onConfirm();
    await flushPromises();

    expect(mocks.documentShareCreate).toHaveBeenCalledWith(
      expect.objectContaining({ documentId: '1' }),
    );
    expect(wrapper.text()).toContain('/s/code1');
    expect(wrapper.find('.selector-field').exists()).toBe(false);
  });

  it('未选择文档时给出提示且不发起创建', async () => {
    const wrapper = await open();

    await mocks.modalOptions.onConfirm();
    await flushPromises();

    expect(mocks.documentShareCreate).not.toHaveBeenCalled();
    expect(wrapper.find('.selector-field').exists()).toBe(true);
  });

  it('部分失败时展示成功链接与失败红字', async () => {
    const second = { ...shareable, id: '3', name: '报销制度.pdf' };
    mocks.documentShareCreate
      .mockResolvedValueOnce({ id: '1', shareCode: 'code1' })
      .mockRejectedValueOnce(new Error('仅已发布文档可以分享'));
    const wrapper = await open({ documents: [shareable, second] });

    expect(field(wrapper).props('modelValue')).toEqual(['1', '3']);

    await mocks.modalOptions.onConfirm();
    await flushPromises();

    expect(wrapper.text()).toContain('/s/code1');
    const failed = wrapper.find('.text-red-500');
    expect(failed.exists()).toBe(true);
    expect(failed.text()).toContain('报销制度.pdf');
    expect(failed.text()).toContain('仅已发布文档可以分享');
  });
});
