import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentUploadModal from '../document-upload-modal.vue';

const state = vi.hoisted(() => ({
  beforeUpload: null as any,
  clear: vi.fn(),
  confirm: vi.fn(),
  documents: vi.fn(),
  enqueue: vi.fn(() => Promise.resolve()),
  error: vi.fn(),
  limits: vi.fn(),
  retry: vi.fn(() => Promise.resolve()),
  tasks: [] as any[],
}));

vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeDocuments: state.documents,
  aiKnowledgeLimits: state.limits,
}));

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

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string, params?: Record<string, unknown>) =>
      params ? `${key}:${JSON.stringify(params)}` : key,
  }),
}));

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return { RedoOutlined: icon };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  const Modal = {
    name: 'Modal',
    props: ['open', 'title', 'footer'],
    emits: ['cancel'],
    setup(props: any, { slots }: any) {
      return () =>
        props.open
          ? h('div', { class: 'modal' }, [props.title, slots.default?.()])
          : null;
    },
  };
  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type', 'showIcon'],
      setup(props: any) {
        return () => h('div', { class: 'alert' }, props.message);
      },
    },
    Button: {
      name: 'Button',
      props: ['disabled', 'loading', 'size', 'type', 'icon'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'btn',
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          );
      },
    },
    Modal: Object.assign(Modal, { confirm: state.confirm }),
    message: { error: state.error, success: vi.fn() },
    Progress: {
      name: 'Progress',
      props: ['percent', 'showInfo'],
      setup(props: any) {
        return () =>
          h('div', {
            class: 'progress',
            'data-percent': String(props.percent),
          });
      },
    },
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
    Tag: passthrough('Tag'),
    Tooltip: {
      name: 'Tooltip',
      props: ['title'],
      setup(props: any, { slots }: any) {
        return () =>
          h('span', { 'data-tip': props.title ?? '' }, slots.default?.());
      },
    },
    Upload: {
      Dragger: {
        name: 'UploadDragger',
        props: [
          'accept',
          'beforeUpload',
          'disabled',
          'multiple',
          'showUploadList',
        ],
        setup(props: any, { slots }: any) {
          state.beforeUpload = props.beforeUpload;
          return () =>
            h(
              'div',
              {
                class: 'dragger',
                'data-disabled': String(Boolean(props.disabled)),
              },
              slots.default?.(),
            );
        },
      },
    },
  };
});

function file(name: string, size = 3) {
  return new File(['x'.repeat(size)], name, { type: 'application/pdf' });
}

function waitTick() {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

async function settleSelection() {
  await waitTick();
  await flushPromises();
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

function buttonByText(wrapper: ReturnType<typeof mount>, text: string) {
  return wrapper
    .findAll('button.btn')
    .find((button) => button.text().trim() === text);
}

beforeEach(() => {
  vi.clearAllMocks();
  state.beforeUpload = null;
  state.tasks.splice(0);
  state.enqueue.mockReset().mockResolvedValue(undefined);
  state.retry.mockReset().mockResolvedValue(undefined);
  state.limits.mockResolvedValue({
    allowedExtensions: ['.pdf'],
    maxDocumentBytes: 10 * 1024 * 1024,
  });
  state.documents.mockResolvedValue({ rows: [], total: 0 });
});

describe('文档上传弹窗', () => {
  it('展示上传限制与空态提示', async () => {
    const wrapper = mountModal();
    await flushPromises();

    expect(wrapper.text()).toContain('尚未选择文件');
    expect(wrapper.text()).toContain('pages.ai.knowledge.uploadLimitsHint');
    expect(wrapper.text()).toContain('10.0');
    expect(wrapper.text()).toContain('.pdf');
    expect(wrapper.find('.dragger').exists()).toBe(true);
  });

  it('通过拖拽区选择文件后校验并入队，解析档位取库默认', async () => {
    const wrapper = mountModal();
    await flushPromises();

    const dropped = file('a.pdf');
    const result = state.beforeUpload(dropped);
    expect(result).toBe(false);
    await settleSelection();

    expect(state.documents).toHaveBeenCalledWith('kb1', {
      keyword: 'a.pdf',
      pageNum: 1,
      pageSize: 200,
    });
    expect(state.enqueue).toHaveBeenCalledWith('kb1', [dropped], 'Enhanced');
    expect(wrapper.find('.dragger').text()).toContain('制度库');
  });

  it('格式不支持或超出大小限制时拦截并提示，不入队', async () => {
    state.limits.mockResolvedValue({
      allowedExtensions: ['.pdf'],
      maxDocumentBytes: 10,
    });
    mountModal();
    await flushPromises();

    expect(state.beforeUpload(file('a.txt'))).toBe(false);
    expect(state.beforeUpload(file('big.pdf', 20))).toBe(false);
    await settleSelection();

    expect(state.error).toHaveBeenCalledTimes(2);
    expect(state.enqueue).not.toHaveBeenCalled();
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

    state.beforeUpload(duplicate);
    state.beforeUpload(fresh);
    await settleSelection();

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

    state.beforeUpload(duplicate);
    await settleSelection();

    expect(state.confirm).toHaveBeenCalledTimes(1);
    expect(state.enqueue).toHaveBeenCalledWith('kb1', [duplicate], 'Enhanced');
  });

  it('任务列表展示状态、进度、失败原因，支持重试与清除记录', async () => {
    state.tasks.push(
      {
        error: undefined,
        file: file('a.pdf'),
        id: 't1',
        name: 'a.pdf',
        progress: 0,
        size: 3,
        status: 'queued',
      },
      {
        error: undefined,
        file: file('b.pdf'),
        id: 't2',
        name: 'b.pdf',
        progress: 40,
        size: 3,
        status: 'uploading',
      },
      {
        error: undefined,
        file: file('c.pdf'),
        id: 't3',
        name: 'c.pdf',
        progress: 100,
        size: 3,
        status: 'success',
      },
      {
        error: '格式错误',
        file: file('d.pdf'),
        id: 't4',
        name: 'd.pdf',
        progress: 0,
        size: 3,
        status: 'failed',
      },
    );
    const wrapper = mountModal();
    await flushPromises();

    expect(wrapper.text()).toContain('已处理 2 / 4');
    expect(wrapper.text()).toContain('排队中');
    expect(wrapper.text()).toContain('40%');
    expect(wrapper.text()).toContain('已完成');
    expect(wrapper.text()).toContain('格式错误');

    const list = wrapper.find('.overflow-y-auto');
    expect(list.exists()).toBe(true);
    expect(list.classes()).toContain('max-h-64');

    await buttonByText(wrapper, '重试')?.trigger('click');
    expect(state.retry).toHaveBeenCalledWith('kb1', 't4');

    await buttonByText(wrapper, '清除记录')?.trigger('click');
    expect(state.clear).toHaveBeenCalledWith('kb1');
  });

  it('关闭按钮通知父级收起弹窗', async () => {
    const wrapper = mountModal();
    await flushPromises();

    await buttonByText(wrapper, '关闭')?.trigger('click');
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });
});
