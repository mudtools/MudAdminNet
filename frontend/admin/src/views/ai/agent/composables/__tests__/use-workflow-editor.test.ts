import type { AiNodeComponentDescriptor } from '@mud/contracts/ai';

import type { AgentDraftTranslate } from '../agent-draft-context';

import { reactive } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { getDefaultValues } from '../agent-draft-config';
import { useWorkflowEditor } from '../use-workflow-editor';

const api = vi.hoisted(() => ({
  aiOrchestrationCompile: vi.fn(),
  aiOrchestrationComponents: vi.fn(),
}));

vi.mock('@/api/ai/orchestration', () => ({
  aiOrchestrationCompile: (...args: unknown[]) =>
    api.aiOrchestrationCompile(...args),
  aiOrchestrationComponents: (...args: unknown[]) =>
    api.aiOrchestrationComponents(...args),
}));

const t: AgentDraftTranslate = (key) => key;

const components: AiNodeComponentDescriptor[] = [
  {
    category: '基础',
    description: '流程入口',
    displayName: '开始',
    outputContract: '',
    paramSchema: { properties: {}, type: 'object' },
    requiredCapabilities: [],
    supportsStreaming: false,
    summary: '图唯一入口',
    type: 'Begin',
  },
  {
    category: '模型',
    description: '大模型调用',
    displayName: '大模型',
    outputContract: '',
    paramSchema: {
      properties: { modelKey: { type: 'string' } },
      required: ['modelKey'],
      type: 'object',
    },
    requiredCapabilities: [],
    supportsStreaming: true,
    summary: '单次模型调用',
    type: 'Llm',
  },
  {
    category: '控制',
    description: '条件分支门',
    displayName: '条件分支',
    outputContract: 'route',
    paramSchema: { properties: {}, type: 'object' },
    requiredCapabilities: [],
    supportsStreaming: false,
    summary: '出边条件互斥命中',
    type: 'Condition',
  },
  {
    category: '知识',
    description: '知识库检索',
    displayName: '检索',
    outputContract: '',
    paramSchema: {
      properties: {
        knowledgeIds: { items: { type: 'integer' }, type: 'array' },
      },
      required: ['knowledgeIds'],
      type: 'object',
    },
    requiredCapabilities: [],
    supportsStreaming: false,
    summary: '多路召回与重排',
    type: 'Retrieval',
  },
];

function createEditor() {
  const form = reactive(getDefaultValues());
  form.modelKey = 'chat-main';
  const editor = useWorkflowEditor({ form, t });
  return { editor, form };
}

describe('use-workflow-editor', () => {
  const warning = vi.fn();

  beforeEach(() => {
    vi.clearAllMocks();
    Object.defineProperty(window, 'message', {
      configurable: true,
      value: { warning },
    });
    api.aiOrchestrationComponents.mockResolvedValue(components);
  });

  it('组件清单只拉一次，并按后端分类顺序分组', async () => {
    const { editor } = createEditor();

    await editor.loadComponents();
    await editor.loadComponents();

    expect(api.aiOrchestrationComponents).toHaveBeenCalledTimes(1);
    expect(editor.categories.value.map((group) => group.category)).toEqual([
      '基础',
      '模型',
      '控制',
      '知识',
    ]);
    expect(editor.categories.value[1]?.items[0]?.type).toBe('Llm');
  });

  it('加载失败标记状态且不抛出', async () => {
    api.aiOrchestrationComponents.mockRejectedValue(new Error('boom'));
    const { editor } = createEditor();

    await editor.loadComponents();

    expect(editor.componentsLoadFailed.value).toBe(true);
    expect(editor.componentsReady.value).toBe(false);
  });

  it('新增节点生成唯一 ID、按描述符命名，LLM 预填当前模型', async () => {
    const { editor, form } = createEditor();
    await editor.loadComponents();

    editor.addNode('Llm');
    editor.addNode('Llm');

    expect(form.workflow?.nodes).toHaveLength(2);
    expect(form.workflow?.nodes.map((node) => node.nodeId)).toEqual([
      'llm_1',
      'llm_2',
    ]);
    expect(form.workflow?.nodes[0]).toMatchObject({
      name: '大模型 1',
      params: { modelKey: 'chat-main' },
      type: 'Llm',
    });
    expect(editor.selectedNodeId.value).toBe('llm_2');
  });

  it('删除节点时连带清理引用它的边', async () => {
    const { editor, form } = createEditor();
    await editor.loadComponents();
    editor.addNode('Llm');
    editor.addNode('Retrieval');
    editor.addEdge('llm_1', 'retrieval_2', 'sequential');
    editor.selectNode('llm_1');

    editor.removeNode('llm_1');

    expect(form.workflow?.nodes).toHaveLength(1);
    expect(form.workflow?.edges).toHaveLength(0);
    expect(editor.selectedNodeId.value).toBe('');
  });

  it('拒绝自环与同语义重复边，接受合法边', async () => {
    const { editor, form } = createEditor();
    await editor.loadComponents();
    editor.addNode('Llm');
    editor.addNode('Retrieval');

    expect(editor.addEdge('llm_1', 'llm_1', 'sequential')).toBe(false);
    expect(editor.addEdge('', 'retrieval_2', 'sequential')).toBe(false);
    expect(editor.addEdge('llm_1', 'retrieval_2', 'sequential')).toBe(true);
    expect(editor.addEdge('llm_1', 'retrieval_2', 'sequential')).toBe(false);
    expect(form.workflow?.edges).toHaveLength(1);
  });

  it('更新边时忽略 undefined 补丁，避免误清条件', async () => {
    const { editor, form } = createEditor();
    await editor.loadComponents();
    editor.addNode('Llm');
    editor.addNode('Retrieval');
    editor.addEdge('llm_1', 'retrieval_2', 'branch');
    editor.updateEdge(0, { condition: 'score > 0.5' });
    editor.updateEdge(0, { condition: undefined });

    expect(form.workflow?.edges[0]).toMatchObject({
      condition: 'score > 0.5',
      kind: 'branch',
    });
  });

  it('编译成功回填结果且不打扰用户', async () => {
    const { editor, form } = createEditor();
    api.aiOrchestrationCompile.mockResolvedValue({
      compilerVersion: '1',
      issues: [],
      schemaVersion: 1,
      semanticHash: 'hash-1',
      success: true,
    });

    await editor.compile();

    expect(api.aiOrchestrationCompile).toHaveBeenCalledWith(
      expect.objectContaining({ edges: [], nodes: [], schemaVersion: 1 }),
    );
    expect(editor.lastResult.value?.success).toBe(true);
    expect(editor.issues.value).toEqual([]);
    expect(warning).not.toHaveBeenCalled();
    // 编译不得改动 DSL：问题定位依赖用户原始输入
    expect(form.workflow).toMatchObject({ edges: [], nodes: [] });
  });

  it('编译失败按 nodeId + field 回显并提示条数', async () => {
    const { editor } = createEditor();
    api.aiOrchestrationCompile.mockResolvedValue({
      compilerVersion: '1',
      issues: [
        {
          code: 'REQUIRED',
          field: 'modelKey',
          message: '缺模型',
          nodeId: 'llm_1',
        },
      ],
      schemaVersion: 1,
      success: false,
    });

    await editor.compile();

    expect(editor.issues.value[0]).toMatchObject({
      field: 'modelKey',
      nodeId: 'llm_1',
    });
    expect(warning).toHaveBeenCalledWith('pages.ai.agent.compileFailedCount');
  });

  it('编译请求异常时给出可重试文案', async () => {
    const { editor } = createEditor();
    api.aiOrchestrationCompile.mockRejectedValue(new Error('network'));

    await editor.compile();

    expect(editor.compileError.value).toBe('pages.ai.agent.compileError');
    expect(editor.compiling.value).toBe(false);
  });
  it('画布连线按分支门自动使用 branch 并给后续出边生成非空条件', async () => {
    const { editor, form } = createEditor();
    await editor.loadComponents();

    const gateId = editor.addNode('Condition', { x: 300, y: 80 });
    editor.addNode('Llm');
    editor.addNode('Retrieval');
    const targetIds = (form.workflow?.nodes ?? [])
      .filter((node) => node.nodeId !== gateId)
      .map((node) => node.nodeId);
    const first = targetIds[0] ?? '';
    const second = targetIds[1] ?? '';

    expect(editor.connectNodes(gateId, first)).toBe(true);
    expect(editor.connectNodes(gateId, second)).toBe(true);
    expect(form.workflow?.layout?.[gateId]).toEqual({ x: 300, y: 80 });
    const kinds = form.workflow?.edges.map((edge) => edge.kind);
    expect(kinds).toEqual(['branch', 'branch']);
    expect(form.workflow?.edges[1]?.condition).toBeTruthy();

    expect(editor.connectNodes(gateId, first)).toBe(false);
    expect(editor.addNode('Retrieval', { x: 20, y: 30 }, gateId)).toContain(
      'retrieval',
    );
  });

  it('自动布局写入 layout，删除节点同步清理 layout 与边选中态', async () => {
    const { editor, form } = createEditor();
    await editor.loadComponents();
    const a = editor.addNode('Begin');
    const b = editor.addNode('Llm', { x: 40, y: 300 }, a);

    editor.selectEdge(0);
    expect(editor.selectedEdgeIndex.value).toBe(0);
    editor.selectNode(a);
    expect(editor.selectedEdgeIndex.value).toBe(-1);

    editor.autoLayout();
    const layoutA = form.workflow?.layout?.[a];
    const layoutB = form.workflow?.layout?.[b];
    expect(layoutA).toBeTruthy();
    expect(layoutB?.x ?? 0).toBeGreaterThan(layoutA?.x ?? 0);

    editor.setNodePosition(b, { x: 500.4, y: 120.6 });
    expect(form.workflow?.layout?.[b]).toEqual({ x: 500, y: 121 });

    editor.selectEdge(0);
    editor.removeNode(b);
    expect(form.workflow?.layout?.[b]).toBeUndefined();
    expect(editor.selectedEdgeIndex.value).toBe(-1);
  });
});

describe('setNodeParams 与画布卡片摘要', () => {
  it('切换模型参数后节点模型摘要同步更新', async () => {
    const { summarizeNode } =
      await import('../../edit/orchestration/workflow-node-style');
    api.aiOrchestrationComponents.mockResolvedValue(components);
    const { editor } = createEditor();
    await editor.loadComponents();

    const nodeId = editor.addNode('Llm');
    const node = () => {
      const found = editor.workflow.value?.nodes.find(
        (n) => n.nodeId === nodeId,
      );
      if (!found) throw new Error('node missing');
      return found;
    };
    expect(summarizeNode(node())).toBe('chat-main');

    editor.setNodeParams(nodeId, { ...node().params, modelKey: 'chat-next' });
    expect(node().params?.modelKey).toBe('chat-next');
    expect(summarizeNode(node())).toBe('chat-next');
  });
});
