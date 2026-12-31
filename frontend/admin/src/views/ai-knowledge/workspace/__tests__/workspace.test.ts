import { flushPromises, mount } from '@vue/test-utils';

import workspaceRoutes from '@/router/routes/modules/ai-knowledge-workspace';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentsPage from '../index.vue';

const state = vi.hoisted(() => ({
  allowed: new Set<string>(),
  push: vi.fn(),
  query: {} as Record<string, string>,
  setTabTitle: vi.fn(),
}));

const api = vi.hoisted(() => ({ aiKnowledgeWorkspace: vi.fn() }));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('vue-router', () => ({
  useRoute: () => ({ query: state.query }),
  useRouter: () => ({ push: state.push }),
}));

vi.mock('@/components', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Page: passthrough('Page'),
    useVbenModal: () => [
      passthrough('KnowledgeGrantsModal'),
      { open: vi.fn(), setData: vi.fn() },
    ],
  };
});

vi.mock('@/components/access', () => ({
  useAccess: () => ({
    hasAccessByCodes: (codes: string[]) =>
      codes.every((code) => state.allowed.has(code)),
  }),
}));

vi.mock('@/hooks', () => ({
  useTabs: () => ({ setTabTitle: state.setTabTitle }),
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
  const Alert = {
    name: 'Alert',
    props: ['message', 'type', 'showIcon'],
    setup(props: any) {
      return () => h('div', { class: 'alert' }, props.message);
    },
  };
  const Switch = {
    name: 'Switch',
    props: ['checked', 'disabled', 'size'],
    emits: ['update:checked'],
    setup(props: { checked?: boolean; disabled?: boolean }, { emit }: any) {
      return () =>
        h('button', {
          class: 'switch',
          disabled: props.disabled,
          onClick: () => emit('update:checked', !props.checked),
        });
    },
  };
  return {
    Alert,
    Button: {
      name: 'Button',
      props: ['type'],
      emits: ['click'],
      setup(_: unknown, { slots, emit }: any) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    Empty: {
      name: 'Empty',
      props: ['description'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'empty' }, [props.description, slots.default?.()]);
      },
    },
    Spin: passthrough('Spin', ['spinning', 'styles']),
    TabPane: passthrough('TabPane', ['tab']),
    Tabs: passthrough('Tabs', ['activeKey']),
    Select: passthrough('Select', [
      'value',
      'options',
      'placeholder',
      'disabled',
    ]),
    Table: passthrough('Table', [
      'columns',
      'dataSource',
      'loading',
      'rowKey',
      'pagination',
      'scroll',
    ]),
    Tag: passthrough('Tag', ['color']),
    Tooltip: passthrough('Tooltip', ['title']),
    Switch,
    message: {
      success: vi.fn(),
      error: vi.fn(),
      info: vi.fn(),
      warning: vi.fn(),
    },
  };
});

vi.mock('../documents-panel.vue', () => ({
  default: {
    name: 'DocumentsPanel',
    props: ['knowledge', 'knowledgeId', 'refreshToken'],
    setup: () => () => null,
  },
}));
vi.mock('../references-panel.vue', () => ({
  default: { name: 'ReferencesPanel', setup: () => () => null },
}));
vi.mock('../verify-panel.vue', () => ({
  default: { name: 'VerifyPanel', setup: () => () => null },
}));
vi.mock('../grants-panel.vue', () => ({
  default: { name: 'GrantsPanel', setup: () => () => null },
}));
vi.mock('../pipeline-panel.vue', () => ({
  default: { name: 'PipelinePanel', setup: () => () => null },
}));
// 编译面板自带独立轮询，本用例只关心索引进度驱动的刷新令牌，避免跨功能耦合
vi.mock('../compile-panel.vue', () => ({
  default: {
    name: 'CompilePanel',
    props: ['knowledgeId', 'refreshToken'],
    setup: () => () => null,
  },
}));
vi.mock('../../components/knowledge-grants-modal.vue', () => ({
  default: { name: 'KnowledgeGrantsModal', setup: () => () => null },
}));

function workspace(overrides: Record<string, unknown> = {}) {
  return {
    canEditDocuments: true,
    canManage: true,
    canQuery: true,
    canRead: true,
    documentCount: 3,
    embeddingDimension: 1024,
    embeddingModelKey: 'embedding',
    failedDocumentCount: 0,
    id: 5,
    indexingDocuments: [],
    name: '测试知识库',
    readyDocumentCount: 3,
    status: '0',
    syncingDocumentCount: 0,
    ...overrides,
  };
}

/** 编译面板的 a-select-option 标签仅占位渲染，未解析时只产生噪音告警 */
function mountWorkspace() {
  return mount(DocumentsPage, {
    global: { stubs: { 'a-select-option': true } },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.allowed = new Set(['ai:knowledge:document:list']);
  state.query = {};
  api.aiKnowledgeWorkspace.mockResolvedValue(workspace());
});

describe('文档工作台页面', () => {
  it('缺少 knowledgeId 时展示「未指定知识库」且不发请求', async () => {
    const wrapper = mountWorkspace();
    await flushPromises();

    expect(wrapper.text()).toContain('未指定知识库');
    expect(api.aiKnowledgeWorkspace).not.toHaveBeenCalled();
  });

  it('knowledgeId 非数字时同样按未指定处理', async () => {
    state.query = { knowledgeId: 'abc' };
    const wrapper = mountWorkspace();
    await flushPromises();

    expect(wrapper.text()).toContain('未指定知识库');
    expect(api.aiKnowledgeWorkspace).not.toHaveBeenCalled();
  });

  it('无 document:list 权限时展示无权限空态且不发请求', async () => {
    state.allowed = new Set<string>();
    state.query = { knowledgeId: '5' };
    const wrapper = mountWorkspace();
    await flushPromises();

    expect(wrapper.text()).toContain('当前账号无权查看知识文档');
    expect(api.aiKnowledgeWorkspace).not.toHaveBeenCalled();
  });

  it('workspace 返回 null 时展示「不存在或已停用」', async () => {
    state.query = { knowledgeId: '5' };
    api.aiKnowledgeWorkspace.mockResolvedValue(null);
    const wrapper = mountWorkspace();
    await flushPromises();

    expect(api.aiKnowledgeWorkspace).toHaveBeenCalledWith('5');
    expect(wrapper.text()).toContain('知识库不存在或已停用');
  });

  it('加载成功后以字符串写入 tab 标题（非 ComputedRef）', async () => {
    state.query = { knowledgeId: '5' };
    mountWorkspace();
    await flushPromises();

    expect(state.setTabTitle).toHaveBeenCalledWith('测试知识库 · 文档');
    expect(typeof state.setTabTitle.mock.calls[0]?.[0]).toBe('string');
  });

  it('工作台路由声明标签页图标', () => {
    const route = workspaceRoutes.find(
      (item) => item.name === 'AiKnowledgeWorkspace',
    );
    expect(route?.meta?.icon).toBe('lucide:book-open-text');
  });

  it('停用库展示常驻停用提示', async () => {
    state.query = { knowledgeId: '5' };
    api.aiKnowledgeWorkspace.mockResolvedValue(workspace({ status: '1' }));
    const wrapper = mountWorkspace();
    await flushPromises();

    expect(wrapper.text()).toContain('知识库已停用');
  });

  it('校对同步纳入同步计数：计数变化时推进面板刷新令牌', async () => {
    vi.useFakeTimers();
    try {
      state.query = { knowledgeId: '5' };
      api.aiKnowledgeWorkspace
        .mockResolvedValueOnce(
          workspace({ indexingDocuments: [], syncingDocumentCount: 1 }),
        )
        .mockResolvedValue(
          workspace({ indexingDocuments: [], syncingDocumentCount: 0 }),
        );

      const wrapper = mountWorkspace();
      await flushPromises();
      const panel = wrapper.findComponent({ name: 'DocumentsPanel' });
      expect(panel.props('refreshToken')).toBe(0);

      await vi.advanceTimersByTimeAsync(5000);
      await flushPromises();

      expect(panel.props('refreshToken')).toBe(1);
      wrapper.unmount();
    } finally {
      vi.useRealTimers();
    }
  });

  it('轮询发现索引进度变化时推进面板刷新令牌', async () => {
    vi.useFakeTimers();
    try {
      state.query = { knowledgeId: '5' };
      const indexing = (stage: number, progress: number) => ({
        cancelRequested: false,
        fileName: 'a.pdf',
        id: 1,
        indexProgress: progress,
        indexStage: stage,
      });
      api.aiKnowledgeWorkspace
        .mockResolvedValueOnce(
          workspace({
            indexingDocuments: [indexing(1, 10)],
            syncingDocumentCount: 1,
          }),
        )
        .mockResolvedValue(
          workspace({
            indexingDocuments: [indexing(2, 50)],
            syncingDocumentCount: 1,
          }),
        );

      const wrapper = mountWorkspace();
      await flushPromises();
      const panel = wrapper.findComponent({ name: 'DocumentsPanel' });
      expect(panel.props('refreshToken')).toBe(0);

      await vi.advanceTimersByTimeAsync(5000);
      await flushPromises();

      expect(panel.props('refreshToken')).toBe(1);
      wrapper.unmount();
    } finally {
      vi.useRealTimers();
    }
  });
});
