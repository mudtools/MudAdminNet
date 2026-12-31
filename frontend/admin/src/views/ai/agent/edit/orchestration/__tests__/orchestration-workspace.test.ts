import { flushPromises, mount } from '@vue/test-utils';
import { nextTick, reactive, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { AGENT_DRAFT_CONTEXT_KEY } from '../../../composables/agent-draft-context';
import OrchestrationWorkspace from '../orchestration-workspace.vue';

const api = vi.hoisted(() => ({
  aiAgentProjectOrchestration: vi.fn(),
  aiOrchestrationCompile: vi.fn(),
  aiOrchestrationComponents: vi.fn(),
}));

vi.mock('@/api/ai/agent', () => ({
  aiAgentProjectOrchestration: api.aiAgentProjectOrchestration,
}));
vi.mock('@/api/ai/orchestration', () => ({
  aiOrchestrationCompile: api.aiOrchestrationCompile,
  aiOrchestrationComponents: api.aiOrchestrationComponents,
}));
vi.mock('vue-i18n', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));
vi.mock('antdv-next', () => ({
  Alert: {
    name: 'Alert',
    props: ['message', 'type', 'closable'],
    render() {
      return null;
    },
  },
  Button: { name: 'Button', render: () => null },
}));
vi.mock('@antdv-next/icons', () => ({
  BranchesOutlined: { render: () => null },
  PlayCircleOutlined: { render: () => null },
  SlidersOutlined: { render: () => null },
}));
vi.mock('../orchestration-canvas.vue', () => ({
  default: {
    name: 'OrchestrationCanvas',
    props: ['editor', 'canRedo', 'canUndo', 'runStates'],
    emits: ['redo', 'undo'],
    methods: {
      centerNode() {},
      fitView() {},
    },
    setup() {
      return () => null;
    },
  },
}));
vi.mock('../orchestration-palette.vue', () => ({
  default: {
    name: 'OrchestrationPalette',
    render: () => null,
  },
}));
vi.mock('../orchestration-inspector.vue', () => ({
  default: {
    name: 'OrchestrationInspector',
    render: () => null,
  },
}));
vi.mock('../orchestration-empty-illustration.vue', () => ({
  default: {
    name: 'OrchestrationEmptyIllustration',
    render: () => null,
  },
}));
vi.mock('../orchestration-trial-panel.vue', () => ({
  default: {
    name: 'OrchestrationTrialPanel',
    render: () => null,
  },
}));

function createGraph(name = '初始节点') {
  return {
    edges: [],
    nodes: [{ name, nodeId: 'llm_1', params: {}, type: 'Llm' }],
    schemaVersion: 1,
  };
}

function createContext() {
  const form = reactive({
    knowledgeIds: [],
    modelKey: 'chat-main',
    orchestrationMode: 'graph' as 'config' | 'graph',
    promptKey: 'system.assistant',
    toolNames: [],
    workflow: createGraph() as null | Record<string, unknown>,
  });
  const draft = {
    currentAgentId: ref('agent-1'),
    openPreview: vi.fn(),
    sessionKey: ref(1),
  };
  const saveNow = vi.fn(async () => ({
    conflict: false,
    created: false,
    ok: true,
  }));
  return {
    context: {
      createPrompt: vi.fn(),
      draft,
      form,
      options: {},
      saveNow,
      t: (key: string) => key,
    },
    draft,
    form,
    saveNow,
  };
}

function mountWorkspace(overrides?: {
  confirm?: ReturnType<typeof vi.fn>;
  context?: ReturnType<typeof createContext>;
}) {
  const ctx = overrides?.context ?? createContext();
  const confirm =
    overrides?.confirm ??
    vi.fn((options: { onOk?: () => Promise<void> }) => {
      void options;
    });
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm, error: vi.fn() },
  });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: {
      error: vi.fn(),
      open: vi.fn(),
      success: vi.fn(),
      warning: vi.fn(),
    },
  });
  const wrapper = mount(OrchestrationWorkspace, {
    global: {
      provide: { [AGENT_DRAFT_CONTEXT_KEY]: ctx.context },
      stubs: {
        'a-button': {
          emits: ['click'],
          template:
            '<button type="button" @click="$emit(\'click\')"><slot /></button>',
        },
      },
    },
  });
  return { ...ctx, confirm, wrapper };
}

describe('编排工作区生命周期', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    api.aiOrchestrationComponents.mockResolvedValue([]);
    api.aiOrchestrationCompile.mockResolvedValue({
      issues: [],
      semanticHash: 'hash',
      success: true,
    });
  });

  it('切换会话身份时复位撤销栈、选中态并重新编译', async () => {
    const h = mountWorkspace();
    await flushPromises();
    expect(api.aiOrchestrationCompile).toHaveBeenCalledTimes(1);
    const canvas = h.wrapper.findComponent({ name: 'OrchestrationCanvas' });
    const editor = canvas.props('editor') as {
      selectedNodeId: { value: string };
      selectNode: (nodeId: string) => void;
    };
    editor.selectNode('llm_1');
    expect(editor.selectedNodeId.value).toBe('llm_1');

    // 制造一次跨会话的撤销历史
    const oldNodes = (h.form.workflow as { nodes: { name: string }[] }).nodes;
    (oldNodes[0] as { name: string }).name = '旧会话修改';
    await nextTick();
    await new Promise((resolve) => setTimeout(resolve, 450));
    expect(canvas.props('canUndo')).toBe(true);

    h.form.workflow = createGraph('新会话节点');
    h.draft.sessionKey.value += 1;
    await flushPromises();

    expect(editor.selectedNodeId.value).toBe('');
    expect(api.aiOrchestrationCompile).toHaveBeenCalledTimes(2);
    expect(canvas.props('canUndo')).toBe(false);

    canvas.vm.$emit('undo');
    await nextTick();
    const newNodes = (h.form.workflow as { nodes: { name: string }[] }).nodes;
    expect((newNodes[0] as { name: string }).name).toBe('新会话节点');
  });

  it('会话切换为无图配置时清空旧图编译问题', async () => {
    api.aiOrchestrationCompile.mockResolvedValueOnce({
      issues: [
        {
          code: 'NODE_PARAM_MISSING',
          field: 'params.modelKey',
          message: '旧图缺少模型',
          nodeId: 'llm_1',
        },
      ],
      semanticHash: 'hash',
      success: false,
    });
    const h = mountWorkspace();
    await flushPromises();
    const canvas = h.wrapper.findComponent({ name: 'OrchestrationCanvas' });
    const editor = canvas.props('editor') as {
      issues: { value: unknown[] };
    };
    expect(editor.issues.value).toHaveLength(1);

    h.form.orchestrationMode = 'config';
    h.form.workflow = null;
    h.draft.sessionKey.value += 1;
    await flushPromises();

    expect(editor.issues.value).toHaveLength(0);
  });

  it('进入编排图后二次保存失败时回滚本地投影状态', async () => {
    const ctx = createContext();
    ctx.form.orchestrationMode = 'config';
    ctx.form.workflow = null;
    api.aiAgentProjectOrchestration.mockResolvedValue({
      warnings: [],
      workflow: createGraph('投影节点'),
    });
    ctx.saveNow
      .mockResolvedValueOnce({ conflict: false, created: false, ok: true })
      .mockResolvedValueOnce({ conflict: false, created: false, ok: false });
    const h = mountWorkspace({ context: ctx });
    await flushPromises();

    await h.wrapper.find('button').trigger('click');
    await flushPromises();

    expect(api.aiAgentProjectOrchestration).toHaveBeenCalledTimes(1);
    expect(ctx.saveNow).toHaveBeenCalledTimes(2);
    expect(ctx.form.orchestrationMode).toBe('config');
    expect(ctx.form.workflow).toBeNull();
  });

  it('移除编排图保存失败时恢复原图并保持图视图', async () => {
    const ctx = createContext();
    ctx.saveNow.mockResolvedValue({
      conflict: false,
      created: false,
      ok: false,
    });
    let confirmOptions: undefined | { onOk?: () => Promise<void> };
    const confirm = vi.fn((options: { onOk?: () => Promise<void> }) => {
      confirmOptions = options;
    });
    const h = mountWorkspace({ context: ctx, confirm });
    await flushPromises();

    (h.wrapper.vm as any).removeOrchestration();
    await confirmOptions?.onOk?.();
    await flushPromises();

    expect(confirm).toHaveBeenCalledTimes(1);
    expect(ctx.saveNow).toHaveBeenCalledWith(false);
    expect(ctx.form.orchestrationMode).toBe('graph');
    expect(ctx.form.workflow).not.toBeNull();
  });
});
