import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import VerifyPanel from '../components/verify-panel.vue';

const state = vi.hoisted(() => ({
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
}));

const api = vi.hoisted(() => ({
  aiKnowledgePreview: vi.fn(),
  aiKnowledgeRerankModels: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/views/ai/assistant/platform', () => ({
  useAdminAiPlatform: () => ({}),
}));

vi.mock('@mud/ai/views', () => ({
  AiDialog: {
    name: 'AiDialog',
    props: [
      'embedded',
      'knowledgeBaseId',
      'platform',
      'scopeName',
      'showSessionSidebar',
    ],
    setup: () => () => null,
  },
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  const TextArea = {
    name: 'TextArea',
    props: ['value', 'rows', 'maxlength', 'placeholder'],
    emits: ['update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h('textarea', {
          onInput: (event: any) => emit('update:value', event.target.value),
          value: props.value,
        });
    },
  };
  const Input = Object.assign(passthrough('Input', ['value']), { TextArea });
  const Select = {
    name: 'Select',
    props: [
      'allowClear',
      'loading',
      'optionFilterProp',
      'options',
      'placeholder',
      'showSearch',
      'value',
    ],
    emits: ['change', 'update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h(
          'select',
          {
            class: 'select',
            onChange: (event: any) => {
              const value = event.target.value || undefined;
              emit('update:value', value);
              emit('change', value);
            },
            value: props.value ?? '',
          },
          [
            h('option', { value: '' }, props.placeholder ?? ''),
            ...(props.options ?? []).map((option: any) =>
              h('option', { value: option.value }, option.label),
            ),
          ],
        );
    },
  };
  const Alert = {
    name: 'Alert',
    props: ['message', 'type', 'showIcon'],
    setup(props: any) {
      return () => h('div', { class: 'alert' }, props.message);
    },
  };
  return {
    Alert,
    Button: {
      name: 'Button',
      props: ['loading', 'type'],
      emits: ['click'],
      setup(_: unknown, { slots, emit }: any) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    Empty: {
      name: 'Empty',
      props: ['description'],
      setup(props: any) {
        return () => h('div', { class: 'empty' }, props.description);
      },
    },
    Input,
    InputNumber: passthrough('InputNumber', ['value', 'min', 'max', 'step']),
    message: state.message,
    Segmented: {
      name: 'Segmented',
      props: ['options', 'size', 'value'],
      emits: ['update:value'],
      setup(props: any) {
        return () =>
          h(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              h('span', { class: 'segmented-label' }, option.label),
            ),
          );
      },
    },
    Select,
    Switch: passthrough('Switch', ['checked', 'size']),
    Tag: passthrough('Tag', ['color']),
    Tooltip: passthrough('Tooltip', ['title']),
  };
});

const chunksDrawerStub = {
  name: 'KnowledgeChunksDrawer',
  props: ['documentId', 'fileName', 'focusChunkId', 'knowledgeId', 'open'],
  template: '<div class="chunks" />',
};

function mountPanel(props: Record<string, unknown> = {}) {
  return mount(VerifyPanel, {
    global: { stubs: { KnowledgeChunksDrawer: chunksDrawerStub } },
    props: {
      canChat: true,
      canPreview: true,
      canRead: true,
      knowledgeId: '5',
      knowledgeName: '测试知识库',
      readyCount: 3,
      ...props,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  api.aiKnowledgePreview.mockResolvedValue({
    elapsedMilliseconds: 5,
    items: [],
    trace: null,
  });
  api.aiKnowledgeRerankModels.mockResolvedValue([
    { modelKey: 'rerank-bge', displayName: 'BGE 重排', enabled: true },
    { modelKey: 'rerank-off', displayName: '停用重排', enabled: false },
  ]);
});

describe('召回与自验面板', () => {
  it('有 query + ReadBit 时展示召回测试页签', async () => {
    const wrapper = mountPanel();
    await flushPromises();

    expect(wrapper.text()).toContain('召回测试');
  });

  it('仅具备 read（无 query）时不展示召回测试，仅保留问答自验', async () => {
    const wrapper = mountPanel({ canPreview: false });
    await flushPromises();

    expect(wrapper.text()).not.toContain('召回测试');
    expect(wrapper.text()).toContain('问答自验');
  });

  it('两者都无权限时展示无权限空态', async () => {
    const wrapper = mountPanel({ canChat: false, canPreview: false });
    await flushPromises();

    expect(wrapper.text()).toContain('当前账号无权执行召回测试或问答自验');
  });

  it('重排下拉默认值来自工作台库配置', async () => {
    const wrapper = mountPanel({ rerankModelKey: 'rerank-bge' });
    await flushPromises();

    expect(api.aiKnowledgeRerankModels).toHaveBeenCalledTimes(1);
    const select = wrapper.find('select');
    expect((select.element as HTMLSelectElement).value).toBe('rerank-bge');
    expect(wrapper.text()).toContain('BGE 重排');
    expect(wrapper.text()).toContain('停用重排');
  });

  it('召回载荷随重排选择变化：默认携带库配置，清空后不带字段', async () => {
    const wrapper = mountPanel({ rerankModelKey: 'rerank-bge' });
    await flushPromises();
    await wrapper.find('textarea').setValue('如何报销');
    const runButton = wrapper
      .findAll('button')
      .find((node) => node.text() === '测试召回');

    await runButton?.trigger('click');
    await flushPromises();
    expect(api.aiKnowledgePreview).toHaveBeenLastCalledWith(
      expect.objectContaining({ rerankModelKey: 'rerank-bge' }),
    );

    await wrapper.find('select').setValue('');
    await runButton?.trigger('click');
    await flushPromises();
    expect(api.aiKnowledgePreview.mock.calls.at(-1)?.[0]).toHaveProperty(
      'rerankModelKey',
      undefined,
    );
  });

  it('重排模型列表加载失败降级为不启用且不阻断召回', async () => {
    api.aiKnowledgeRerankModels.mockRejectedValue(new Error('403'));
    const wrapper = mountPanel();
    await flushPromises();

    expect(state.message.warning).toHaveBeenCalledWith('403');
    await wrapper.find('textarea').setValue('如何报销');
    const runButton = wrapper
      .findAll('button')
      .find((node) => node.text() === '测试召回');
    await runButton?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgePreview).toHaveBeenCalledWith(
      expect.objectContaining({ query: '如何报销' }),
    );
    expect(api.aiKnowledgePreview.mock.calls.at(-1)?.[0]).toHaveProperty(
      'rerankModelKey',
      undefined,
    );
  });

  it('空查询给出提示，输入后以本库调用召回接口', async () => {
    const wrapper = mountPanel();
    await flushPromises();
    const runButton = wrapper
      .findAll('button')
      .find((node) => node.text() === '测试召回');
    expect(runButton).toBeTruthy();
    if (!runButton) {
      throw new Error('未找到测试召回按钮');
    }

    await runButton.trigger('click');
    expect(state.message.warning).toHaveBeenCalled();

    await wrapper.find('textarea').setValue('如何报销');
    await runButton.trigger('click');
    await flushPromises();
    expect(api.aiKnowledgePreview).toHaveBeenCalledWith(
      expect.objectContaining({ knowledgeIds: ['5'], query: '如何报销' }),
    );
  });

  it('问答引用按召回结果自带的 documentId/fileName 打开分段（不依赖文档列表）', async () => {
    api.aiKnowledgePreview.mockResolvedValue({
      elapsedMilliseconds: 5,
      items: [
        {
          chunkId: 500,
          documentId: 100,
          fileName: 'a.pdf',
          score: 0.85,
          snippet: 'x',
        },
      ],
      trace: null,
    });
    const wrapper = mountPanel();
    await flushPromises();
    await wrapper.find('textarea').setValue('问题');
    const runButton = wrapper
      .findAll('button')
      .find((node) => node.text() === '测试召回');
    await runButton?.trigger('click');
    await flushPromises();

    const dialog = wrapper.findComponent({ name: 'AiDialog' });
    const platform = dialog.props('platform') as {
      openCitationSource: (citation: {
        chunkId: string;
        documentId: string;
      }) => void;
    };
    platform.openCitationSource({ chunkId: '500', documentId: '100' });
    await flushPromises();

    const drawer = wrapper.findComponent({ name: 'KnowledgeChunksDrawer' });
    expect(drawer.props('documentId')).toBe('100');
    expect(drawer.props('fileName')).toBe('a.pdf');
    expect(drawer.props('focusChunkId')).toBe('500');
  });

  it('无原文读取权限时点击召回结果不打开分段', async () => {
    api.aiKnowledgePreview.mockResolvedValue({
      elapsedMilliseconds: 5,
      items: [
        {
          chunkId: 500,
          documentId: 100,
          fileName: 'a.pdf',
          score: 0.85,
          snippet: 'x',
        },
      ],
      trace: null,
    });
    const wrapper = mountPanel({ canRead: false });
    await flushPromises();
    await wrapper.find('textarea').setValue('问题');
    const runButton = wrapper
      .findAll('button')
      .find((node) => node.text() === '测试召回');
    await runButton?.trigger('click');
    await flushPromises();

    await wrapper.find('.bg-muted\\/40').trigger('click');

    const drawer = wrapper.findComponent({ name: 'KnowledgeChunksDrawer' });
    expect(drawer.props('documentId')).toBeNull();
    expect(drawer.props('open')).toBe(false);
  });
});
