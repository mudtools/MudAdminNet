import type { DocumentItem } from '@/api/document/model';

import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentEditModal from '../document-edit-modal.vue';
import DocumentMoveModal from '../document-move-modal.vue';

const mocks = vi.hoisted(() => ({
  documentBatchMove: vi.fn(),
  documentTagList: vi.fn(),
  documentUpdate: vi.fn(),
  modals: [] as {
    api: Record<string, any>;
    options: Record<string, any>;
  }[],
}));

vi.mock('@/api/document', () => ({
  documentBatchMove: mocks.documentBatchMove,
  documentTagList: mocks.documentTagList,
  documentUpdate: mocks.documentUpdate,
}));
vi.mock('@/views/document/shared', () => ({
  errorMessage: (error: unknown, fallback: string) =>
    error instanceof Error && error.message ? error.message : fallback,
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: Record<string, any>) => {
    const api = {
      close: vi.fn(async () => undefined),
      getData: vi.fn(() => ({})),
      lock: vi.fn(),
      open: vi.fn(),
      setData: vi.fn(),
    };
    mocks.modals.push({ api, options });
    return [
      {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup:
          (_: unknown, { slots }: any) =>
          () =>
            h('div', slots.default?.()),
      },
      api,
    ];
  },
}));
vi.mock('@/views/document/components/document-category-select.vue', () => ({
  default: {
    name: 'DocumentCategorySelect',
    props: ['categories', 'value'],
    emits: ['update:value'],
    setup:
      (props: any, { emit }: any) =>
      () =>
        h(
          'button',
          {
            class: 'pick-category',
            onClick: () => emit('update:value', '2'),
          },
          props.value || '',
        ),
  },
}));
vi.mock('@mud/foundation', () => ({
  FORM_LABEL_COL: { span: 6 },
}));
vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        render('div', slots.default?.()),
  });
  return {
    Form: {
      name: 'AntForm',
      setup(_: unknown, { slots, expose }: any) {
        expose({
          resetFields: vi.fn(),
          validate: vi.fn(async () => undefined),
        });
        return () => render('form', slots.default?.());
      },
    },
    FormItem: passthrough('AntFormItem'),
    Input: {
      name: 'AntInput',
      props: ['maxlength', 'value'],
      emits: ['update:value'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          render('input', {
            class: 'name-input',
            value: props.value,
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
          }),
    },
    message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
    Select: {
      name: 'AntSelect',
      props: ['loading', 'mode', 'options', 'value'],
      emits: ['search', 'update:value'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          render('div', [
            render(
              'button',
              {
                class: 'search-tag',
                onClick: () => emit('search', '  合同  '),
              },
              'search',
            ),
            render(
              'button',
              {
                class: 'pick-tag',
                onClick: () => emit('update:value', ['3']),
              },
              'pick',
            ),
            `options:${(props.options ?? []).map((o: any) => o.value).join(',')}`,
          ]),
    },
  };
});

const record = {
  allowedActions: ['view', 'edit'],
  categoryId: '1',
  categoryName: '制度',
  code: 'DOC-1',
  contentType: 'application/pdf',
  createTime: '2026-01-01T00:00:00Z',
  fileSize: '1024',
  fileSuffix: 'pdf',
  id: '9007199254740993',
  knowledgeImports: [],
  name: '文档一',
  ownerId: 'user-1',
  status: 'Published',
  tagIds: ['1'],
  tags: [{ id: '1', name: '原有标签' }],
  version: 3,
} as unknown as DocumentItem;

function lastModal() {
  const item = mocks.modals.at(-1);
  if (!item) {
    throw new Error('未找到弹窗');
  }
  return item;
}

beforeEach(() => {
  vi.clearAllMocks();
  mocks.modals.length = 0;
  mocks.documentBatchMove.mockResolvedValue(undefined);
  mocks.documentUpdate.mockResolvedValue(undefined);
  mocks.documentTagList.mockResolvedValue({
    rows: [{ id: '3', name: '合同' }],
    total: 1,
  });
});

describe('文档转移弹窗', () => {
  it('未选目标分类时确认被拦截并提示', async () => {
    const wrapper = mount(DocumentMoveModal);
    const { api, options } = lastModal();
    api.getData.mockReturnValue({ categories: [], ids: ['1', '2'] });

    options.onOpenChange(true);
    await flushPromises();
    await options.onConfirm();

    expect(mocks.documentBatchMove).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it('选择分类后提交批量转移并触发刷新', async () => {
    const wrapper = mount(DocumentMoveModal);
    const { api, options } = lastModal();
    api.getData.mockReturnValue({ categories: [], ids: ['1', '2'] });

    options.onOpenChange(true);
    await flushPromises();
    await wrapper.find('.pick-category').trigger('click');
    await options.onConfirm();
    await flushPromises();

    expect(mocks.documentBatchMove).toHaveBeenCalledWith({
      categoryId: '2',
      ids: ['1', '2'],
    });
    expect(wrapper.emitted('reload')).toHaveLength(1);
    wrapper.unmount();
  });
});

describe('文档编辑弹窗', () => {
  it('打开时回显名称、分类与既有标签', async () => {
    const wrapper = mount(DocumentEditModal);
    const { api, options } = lastModal();
    api.getData.mockReturnValue({
      categories: [],
      record,
      tagOptions: [{ label: '远端标签', value: '9' }],
    });

    options.onOpenChange(true);
    await flushPromises();

    const selectText = wrapper.findComponent({ name: 'AntSelect' }).text();
    expect(selectText).toContain('9');
    expect(selectText).toContain('1');
    expect(wrapper.find('input.name-input').element).toHaveProperty(
      'value',
      '文档一',
    );
    wrapper.unmount();
  });

  it('标签搜索去空白后请求并合并选项', async () => {
    const wrapper = mount(DocumentEditModal);
    const { api, options } = lastModal();
    api.getData.mockReturnValue({ record, tagOptions: [] });

    options.onOpenChange(true);
    await flushPromises();
    await wrapper.find('.search-tag').trigger('click');
    await flushPromises();

    expect(mocks.documentTagList).toHaveBeenCalledWith({
      keyword: '合同',
      pageNum: 1,
      pageSize: 50,
    });
    expect(wrapper.findComponent({ name: 'AntSelect' }).text()).toContain('3');
    wrapper.unmount();
  });

  it('确认提交携带版本号与去空白名称', async () => {
    const wrapper = mount(DocumentEditModal);
    const { api, options } = lastModal();
    api.getData.mockReturnValue({
      categories: [],
      record,
      tagOptions: [],
    });

    options.onOpenChange(true);
    await flushPromises();
    await wrapper.find('.pick-category').trigger('click');
    await wrapper.find('.pick-tag').trigger('click');
    await wrapper.find('input.name-input').setValue('  新名字  ');
    await options.onConfirm();
    await flushPromises();

    expect(mocks.documentUpdate).toHaveBeenCalledWith(record.id, {
      categoryId: '2',
      id: record.id,
      name: '新名字',
      tagIds: ['3'],
      version: 3,
    });
    expect(wrapper.emitted('reload')).toHaveLength(1);
    wrapper.unmount();
  });
});
