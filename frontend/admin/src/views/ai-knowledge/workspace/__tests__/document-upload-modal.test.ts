import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentUploadModal from '../document-upload-modal.vue';

const state = vi.hoisted(() => ({
  clear: vi.fn(),
  confirm: vi.fn(),
  documents: vi.fn(),
  enqueue: vi.fn(() => Promise.resolve()),
  error: vi.fn(),
  limits: vi.fn(),
  retry: vi.fn(() => Promise.resolve()),
  shellEmit: null as any,
  shellProps: null as any,
  tasks: [] as any[],
}));

vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeDocuments: state.documents,
  aiKnowledgeLimits: state.limits,
}));

// 字典链路依赖运行时网络，弹窗测试只关心默认档位透传，用带值回退的空替身
vi.mock('@/utils/dict', () => {
  function match(
    options: Array<{ label: string; value: string }>,
    value: unknown,
  ) {
    if (value === undefined || value === null) return undefined;
    const text = String(value);
    return options.find(
      (item) => String(item.value) === text || item.label === text,
    );
  }
  return {
    dictLabel: (
      options: Array<{ label: string; value: string }>,
      value?: null | number | string,
    ): string =>
      value === undefined || value === null
        ? ''
        : (match(options, value)?.label ?? String(value)),
    findDictOption: match,
    getDictOptions: () => [],
    isDictLoading: () => false,
  };
});

vi.mock('@/stores', async () => {
  const { reactive } = await import('vue');
  state.tasks = reactive([]) as any[];
  return {
    useAiKnowledgeUploadStore: () => ({
      clear: state.clear,
      enqueue: state.enqueue,
      retry: state.retry,
      tasksOf: () => state.tasks,
    }),
  };
});

vi.mock('@/components/upload-queue', async () => {
  const { h } = await import('vue');
  return {
    UploadQueueModal: {
      name: 'UploadQueueModal',
      props: [
        'accept',
        'disabled',
        'draggerHint',
        'draggerTitle',
        'open',
        'processFiles',
        'tasks',
        'title',
        'validate',
        'width',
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

vi.mock('@mud/ui/locales', () => ({
  useMudI18n: () => ({
    t: (key: string, params?: Record<string, unknown>) =>
      params ? `${key}:${JSON.stringify(params)}` : key,
  }),
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const Modal = {
    name: 'Modal',
    setup: () => () => null,
  };
  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type', 'showIcon'],
      setup(props: any) {
        return () => h('div', { class: 'alert' }, props.message);
      },
    },
    Modal: Object.assign(Modal, { confirm: state.confirm }),
    message: { error: state.error, success: vi.fn() },
    Select: {
      name: 'Select',
      props: ['value', 'options', 'disabled'],
      setup(props: any) {
        return () =>
          h(
            'span',
            { class: 'select', 'data-value': props.value },
            ((props.options ?? []) as any[]).map((option: any) =>
              h('span', { class: 'select-option' }, option.label),
            ),
          );
      },
    },
    Tooltip: {
      name: 'Tooltip',
      props: ['title'],
      setup(props: any, { slots }: any) {
        return () =>
          h('span', { 'data-tip': props.title ?? '' }, slots.default?.());
      },
    },
  };
});

function file(name: string, size = 3) {
  return new File(['x'.repeat(size)], name, { type: 'application/pdf' });
}

function mountModal(overrides: Record<string, unknown> = {}) {
  return mount(DocumentUploadModal, {
    props: {
      defaultOcrMode: 'Enhanced',
      knowledgeId: 'kb1',
      knowledgeName: '制度库',
      open: true,
      ...overrides,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.shellEmit = null;
  state.shellProps = null;
  state.tasks.splice(0);
  state.enqueue.mockReset().mockResolvedValue(undefined);
  state.retry.mockReset().mockResolvedValue(undefined);
  state.limits.mockResolvedValue({
    allowedExtensions: ['.pdf'],
    maxDocumentBytes: 10 * 1024 * 1024,
    legacyOfficeTargets: [
      { extension: '.doc', target: '.docx' },
      { extension: '.ppt', target: '.pptx' },
      { extension: '.xls', target: '.xlsx' },
    ],
  });
  state.documents.mockResolvedValue({ rows: [], total: 0 });
});

describe('知识库文档上传弹窗', () => {
  it('向公共上传壳透传标题、知识与限制，并展示提示与默认解析档位', async () => {
    const wrapper = mountModal();
    await flushPromises();

    expect(state.shellProps.open).toBe(true);
    expect(state.shellProps.title).toBe('上传文档');
    expect(state.shellProps.draggerTitle).toBe('上传文档');
    expect(state.shellProps.draggerHint).toBe('制度库');
    expect(state.shellProps.accept).toBe('.pdf');
    expect(state.shellProps.tasks).toEqual([]);

    expect(wrapper.text()).toContain('关闭弹窗不会中断上传');
    expect(wrapper.text()).toContain('pages.ai.knowledge.uploadLimitsHint');
    expect(wrapper.text()).toContain('10.0');
    expect(wrapper.text()).toContain('.pdf');
    expect(wrapper.text()).toContain('解析档位');
    expect(wrapper.find('.select').attributes('data-value')).toBe('Enhanced');
  });

  it('打开弹窗时清除已结束的上传记录，关闭时不清理', async () => {
    const wrapper = mountModal({ open: false });
    await flushPromises();
    expect(state.clear).not.toHaveBeenCalled();

    await wrapper.setProps({ open: true });
    expect(state.clear).toHaveBeenCalledWith('kb1');

    state.clear.mockClear();
    await wrapper.setProps({ open: false });
    expect(state.clear).not.toHaveBeenCalled();
  });

  it('预检对音视频给出专用文案，并拦截不支持的格式与超限文件', async () => {
    state.limits.mockResolvedValue({
      allowedExtensions: ['.pdf'],
      rejectedExtensions: ['.mp3', '.mp4'],
      legacyOfficeTargets: [
        { extension: '.doc', target: '.docx' },
        { extension: '.ppt', target: '.pptx' },
        { extension: '.xls', target: '.xlsx' },
      ],
      maxDocumentBytes: 10,
    });
    mountModal();
    await flushPromises();

    expect(state.shellProps.validate(file('a.mp4'))).toContain(
      'pages.ai.knowledge.fileTypeAudioVideo',
    );
    expect(state.shellProps.validate(file('a.doc'))).toContain(
      'pages.ai.knowledge.fileTypeLegacyOffice',
    );
    expect(state.shellProps.validate(file('a.txt'))).toContain(
      'pages.ai.knowledge.fileTypeUnsupported',
    );
    expect(state.shellProps.validate(file('big.pdf', 20))).toContain(
      'pages.ai.knowledge.fileTooLarge',
    );
    expect(state.shellProps.validate(file('ok.pdf', 5))).toBeNull();
  });

  it('选择文件后校验重复并按库默认档位入队', async () => {
    mountModal();
    await flushPromises();

    const dropped = file('a.pdf');
    await state.shellProps.processFiles([dropped]);

    expect(state.documents).toHaveBeenCalledWith('kb1', {
      keyword: 'a.pdf',
      pageNum: 1,
      pageSize: 200,
    });
    expect(state.enqueue).toHaveBeenCalledWith('kb1', [dropped], 'Enhanced');
  });

  it('默认档位变化后新入队任务使用最新档位', async () => {
    const wrapper = mountModal({ defaultOcrMode: 'Basic' });
    await flushPromises();

    await wrapper.setProps({ defaultOcrMode: 'Vision' });
    await state.shellProps.processFiles([file('b.pdf')]);

    expect(state.enqueue).toHaveBeenCalledWith(
      'kb1',
      [expect.any(File)],
      'Vision',
    );
  });

  it('批量选择中的重复文件只确认一次，取消时仅跳过重复文件', async () => {
    const duplicate = file('dup.pdf');
    const fresh = file('new.pdf');
    state.documents.mockImplementation(async (_id: string, query: any) => ({
      rows:
        query.keyword === 'dup.pdf'
          ? [{ fileName: 'dup.pdf', fileSize: duplicate.size }]
          : [],
      total: 0,
    }));
    state.confirm.mockImplementation((options: any) => {
      options.onCancel();
    });
    mountModal();
    await flushPromises();

    await state.shellProps.processFiles([duplicate, fresh]);

    expect(state.confirm).toHaveBeenCalledTimes(1);
    const confirmOptions = state.confirm.mock.calls[0]?.[0] as any;
    expect(confirmOptions.content).toContain('dup.pdf');
    expect(state.enqueue).toHaveBeenCalledTimes(1);
    expect(state.enqueue).toHaveBeenCalledWith('kb1', [fresh], 'Enhanced');
  });

  it('确认继续上传时重复文件一并入队', async () => {
    const duplicate = file('dup.pdf');
    state.documents.mockResolvedValue({
      rows: [{ fileName: 'dup.pdf', fileSize: duplicate.size }],
      total: 1,
    });
    state.confirm.mockImplementation((options: any) => {
      options.onOk();
    });
    mountModal();
    await flushPromises();

    await state.shellProps.processFiles([duplicate]);

    expect(state.confirm).toHaveBeenCalledTimes(1);
    expect(state.enqueue).toHaveBeenCalledWith('kb1', [duplicate], 'Enhanced');
  });

  it('转发公共壳的重试、清除与关闭事件', async () => {
    const wrapper = mountModal();
    await flushPromises();

    state.shellEmit('retry', { id: 't4' });
    expect(state.retry).toHaveBeenCalledWith('kb1', 't4');

    state.shellEmit('clear');
    expect(state.clear).toHaveBeenCalledWith('kb1');

    state.shellEmit('update:open', false);
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });

  it('限制接口失败时提示由服务端校验且不拦截文件', async () => {
    state.limits.mockRejectedValue(new Error('boom'));
    const wrapper = mountModal();
    await flushPromises();

    expect(wrapper.text()).toContain('未能获取上传限制');
    expect(state.shellProps.accept).toBe('');
    expect(state.shellProps.validate(file('a.any'))).toBeNull();
  });

  it('关闭状态下不请求上传限制，打开时才按需拉取', async () => {
    const wrapper = mountModal({ open: false });
    await flushPromises();
    expect(state.limits).not.toHaveBeenCalled();

    await wrapper.setProps({ open: true });
    await flushPromises();
    expect(state.limits).toHaveBeenCalledTimes(1);
  });
});
