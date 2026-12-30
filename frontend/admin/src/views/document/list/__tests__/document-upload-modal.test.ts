import type { DocumentCategory } from '@/api/document/model';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentUploadModal from '../document-upload-modal.vue';

const state = vi.hoisted(() => ({
  categoryValue: '' as string,
  clear: vi.fn(),
  enqueue: vi.fn(() => Promise.resolve()),
  error: vi.fn(),
  policy: vi.fn(),
  retry: vi.fn(() => Promise.resolve()),
  shellEmit: null as any,
  shellProps: null as any,
  tasks: [] as any[],
}));

vi.mock('@/api/document', () => ({
  documentPolicy: state.policy,
}));

vi.mock('@/stores', () => ({
  DOCUMENT_UPLOAD_SCOPE: 'document-center',
  useDocumentUploadStore: () => ({
    clear: state.clear,
    enqueue: state.enqueue,
    retry: state.retry,
    tasksOf: () => state.tasks,
  }),
}));

vi.mock('@/components/upload-queue', async () => {
  const { h } = await import('vue');
  return {
    UploadQueueModal: {
      name: 'UploadQueueModal',
      props: [
        'accept',
        'draggerHint',
        'draggerTitle',
        'open',
        'processFiles',
        'tasks',
        'title',
        'validate',
      ],
      emits: ['clear', 'retry', 'update:open'],
      setup(props: any, { emit, slots }: any) {
        state.shellEmit = emit;
        state.shellProps = props;
        return () =>
          h('div', { class: 'shell' }, [
            slots.alerts?.(),
            slots.options?.(),
            slots.hint?.(),
          ]);
      },
    },
  };
});

vi.mock(
  '@/views/document/components/document-category-select.vue',
  async () => {
    const { h } = await import('vue');
    return {
      default: {
        name: 'DocumentCategorySelect',
        props: ['categories', 'placeholder', 'value'],
        emits: ['update:value'],
        setup(props: any, { emit }: any) {
          return () =>
            h(
              'div',
              {
                class: 'category-select',
                'data-value': props.value ?? '',
                onClick: () => emit('update:value', ''),
              },
              `${props.categories?.length ?? 0}`,
            );
        },
      },
    };
  },
);

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string, params?: Record<string, unknown>) =>
      params ? `${key}:${JSON.stringify(params)}` : key,
  }),
  useMudI18n: () => ({
    t: (key: string, params?: Record<string, unknown>) =>
      params ? `${key}:${JSON.stringify(params)}` : key,
  }),
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type', 'showIcon'],
      setup(props: any) {
        return () => h('div', { class: 'alert' }, props.message);
      },
    },
    message: { error: state.error, success: vi.fn() },
    Select: {
      name: 'Select',
      props: ['options', 'placeholder', 'value'],
      emits: ['update:value'],
      setup(props: any) {
        return () =>
          h('select', {
            class: 'tag-select',
            'data-value': Array.isArray(props.value)
              ? props.value.join(',')
              : String(props.value ?? ''),
          });
      },
    },
  };
});

const categories = [
  { id: 'c1', name: '制度' },
  { id: 'c2', name: '规范' },
] as DocumentCategory[];

function file(name: string, size = 3) {
  return new File(['x'.repeat(size)], name, { type: 'application/pdf' });
}

function mountModal(overrides: Record<string, unknown> = {}) {
  return mount(DocumentUploadModal, {
    props: {
      categories,
      defaultCategoryId: 'c2',
      defaultTagIds: ['t1'],
      open: true,
      tagOptions: [
        { label: '重要', value: 't1' },
        { label: '归档', value: 't2' },
      ],
      ...overrides,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.shellEmit = null;
  state.shellProps = null;
  state.tasks = [];
  state.enqueue.mockReset().mockResolvedValue(undefined);
  state.retry.mockReset().mockResolvedValue(undefined);
  state.policy.mockResolvedValue({
    allowedExtensions: ['.pdf'],
    batchDownloadMaxBytes: '209715200',
    batchOperationMaxCount: 50,
    maxUploadBytes: '10485760',
  });
});

describe('文档中心上传弹窗', () => {
  it('打开时加载策略并透传限制、默认分类与标签', async () => {
    const wrapper = mountModal();
    await flushPromises();

    expect(state.clear).toHaveBeenCalledWith('document-center');
    expect(state.policy).toHaveBeenCalledTimes(1);
    expect(state.shellProps.open).toBe(true);
    expect(state.shellProps.title).toBe('上传文档');
    expect(state.shellProps.accept).toBe('.pdf');
    expect(state.shellProps.tasks).toEqual([]);
    expect(wrapper.find('.category-select').attributes('data-value')).toBe(
      'c2',
    );
    expect(wrapper.find('.tag-select').attributes('data-value')).toBe('t1');
    expect(wrapper.text()).toContain('分类');
    expect(wrapper.text()).toContain('标签');
    expect(wrapper.text()).toContain('关闭弹窗不会中断上传');
    expect(wrapper.text()).toContain('pages.document.list.uploadLimitsHint');
    expect(wrapper.text()).toContain('上传后进入草稿态');
    expect(wrapper.text()).toContain('.pdf');
  });

  it('关闭状态不加载策略，重新打开时清除记录并刷新默认值', async () => {
    const wrapper = mountModal({ open: false });
    await flushPromises();
    expect(state.policy).not.toHaveBeenCalled();
    expect(state.clear).not.toHaveBeenCalled();

    await wrapper.setProps({ open: true });
    await flushPromises();
    expect(state.clear).toHaveBeenCalledWith('document-center');
    expect(state.policy).toHaveBeenCalledTimes(1);
    expect(wrapper.find('.category-select').attributes('data-value')).toBe(
      'c2',
    );
  });

  it('策略失败时提示由服务端校验且不做类型与大小拦截', async () => {
    state.policy.mockRejectedValue(new Error('boom'));
    const wrapper = mountModal({ defaultCategoryId: undefined });
    await flushPromises();

    expect(wrapper.text()).toContain('上传限制获取失败');
    expect(state.shellProps.accept).toBe('');
    expect(state.shellProps.validate(file('a.any', 5))).toBeNull();
    expect(wrapper.find('.category-select').attributes('data-value')).toBe(
      'c1',
    );
  });

  it('预检拦截不支持的类型、超限文件与空文件', async () => {
    state.policy.mockResolvedValue({
      allowedExtensions: ['.pdf'],
      maxUploadBytes: '10',
    });
    mountModal();
    await flushPromises();

    expect(state.shellProps.validate(file('a.txt', 5))).toContain(
      'pages.document.list.unsupportedType',
    );
    expect(state.shellProps.validate(file('noext', 5))).toContain(
      'pages.document.list.noExtension',
    );
    expect(state.shellProps.validate(file('big.pdf', 20))).toContain(
      'pages.document.list.fileSizeExceeded',
    );
    expect(state.shellProps.validate(new File([], 'empty.pdf'))).toBe(
      'pages.document.list.emptyFileNotAllowed',
    );
    expect(state.shellProps.validate(file('ok.pdf', 5))).toBeNull();
  });

  it('选择文件后按批次共享元数据入队，标签修改影响后续任务', async () => {
    const wrapper = mountModal();
    await flushPromises();

    const tagSelect = wrapper.findComponent({ name: 'Select' });
    tagSelect.vm.$emit('update:value', ['t2']);
    await flushPromises();

    const files = [file('a.pdf'), file('b.pdf')];
    await state.shellProps.processFiles(files);

    expect(state.enqueue).toHaveBeenCalledWith('document-center', files, {
      categoryId: 'c2',
      tagIds: ['t2'],
    });
  });

  it('没有可用分类时阻止上传并提示选择分类', async () => {
    const wrapper = mountModal({
      categories: [],
      defaultCategoryId: undefined,
    });
    await flushPromises();

    await state.shellProps.processFiles([file('a.pdf')]);

    expect(state.error).toHaveBeenCalledWith(
      'pages.document.list.selectCategoryRequired',
    );
    expect(state.enqueue).not.toHaveBeenCalled();
    expect(wrapper.find('.category-select').attributes('data-value')).toBe('');
  });

  it('分类被清空后阻止上传并提示选择分类', async () => {
    const wrapper = mountModal();
    await flushPromises();

    await wrapper.find('.category-select').trigger('click');
    expect(wrapper.find('.category-select').attributes('data-value')).toBe('');

    await state.shellProps.processFiles([file('a.pdf')]);

    expect(state.error).toHaveBeenCalledWith(
      'pages.document.list.selectCategoryRequired',
    );
    expect(state.enqueue).not.toHaveBeenCalled();
  });

  it('转发公共壳的重试、清除与关闭事件并透传任务列表', async () => {
    state.tasks = [
      {
        error: undefined,
        file: file('a.pdf'),
        id: 't1',
        name: 'a.pdf',
        payload: { categoryId: 'c2', tagIds: [] },
        progress: 30,
        size: 3,
        status: 'uploading',
      },
    ];
    const wrapper = mountModal();
    await flushPromises();

    expect(state.shellProps.tasks).toEqual(state.tasks);

    state.shellEmit('retry', { id: 't1' });
    expect(state.retry).toHaveBeenCalledWith('document-center', 't1');

    state.shellEmit('clear');
    expect(state.clear).toHaveBeenCalledWith('document-center');

    state.shellEmit('update:open', false);
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });
});
