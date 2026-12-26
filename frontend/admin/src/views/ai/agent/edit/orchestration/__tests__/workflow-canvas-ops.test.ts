import type { AiWorkflowDsl, AiWorkflowNode } from '@mud/contracts/ai';

import type { WorkflowEditorApi } from '../../../composables/workflow-editor-types';

import { describe, expect, it, vi } from 'vitest';

import { duplicateWorkflowNode } from '../workflow-canvas-ops';

function createNode(overrides: Partial<AiWorkflowNode> = {}): AiWorkflowNode {
  return {
    name: '大模型 1',
    nodeId: 'llm_1',
    params: { modelKey: 'deepseek' },
    type: 'Llm',
    ...overrides,
  };
}

function createWorkflow(nodes: AiWorkflowNode[]): AiWorkflowDsl {
  return { edges: [], nodes, schemaVersion: 1 };
}

interface DuplicateTestHarness {
  addNode: ReturnType<typeof vi.fn>;
  editor: WorkflowEditorApi;
  setNodeDisplayName: ReturnType<typeof vi.fn>;
  setNodeParams: ReturnType<typeof vi.fn>;
}

function createHarness(options: {
  node?: AiWorkflowNode | null;
  workflow: AiWorkflowDsl;
}): DuplicateTestHarness {
  const addNode = vi.fn().mockReturnValue('llm_2');
  const setNodeDisplayName = vi.fn();
  const setNodeParams = vi.fn();
  const editor = {
    addNode,
    selectedNode: { value: options.node ?? null },
    setNodeDisplayName,
    setNodeParams,
    workflow: { value: options.workflow },
  } as unknown as WorkflowEditorApi;
  return { addNode, editor, setNodeDisplayName, setNodeParams };
}

describe('duplicateWorkflowNode', () => {
  it('按选中节点坐标右下偏移落点并沿用展示名', () => {
    const node = createNode({ displayName: '主模型' });
    const workflow = createWorkflow([node]);
    workflow.layout = { llm_1: { x: 100, y: 200 } };
    const harness = createHarness({ node, workflow });

    duplicateWorkflowNode(harness.editor);

    expect(harness.addNode).toHaveBeenCalledExactlyOnceWith('Llm', {
      x: 148,
      y: 320,
    });
    expect(harness.setNodeDisplayName).toHaveBeenCalledExactlyOnceWith(
      '主模型',
    );
  });

  it('显式传入节点时复制该节点而非当前选中项', () => {
    const selected = createNode({ nodeId: 'llm_selected', type: 'Tool' });
    const target = createNode({ nodeId: 'llm_target', type: 'Code' });
    const workflow = createWorkflow([selected, target]);
    workflow.layout = { llm_target: { x: 400, y: 60 } };
    const harness = createHarness({ node: selected, workflow });

    duplicateWorkflowNode(harness.editor, target);

    expect(harness.addNode).toHaveBeenCalledExactlyOnceWith('Code', {
      x: 448,
      y: 180,
    });
  });

  it('深拷贝参数，避免副本与原节点共享引用', () => {
    const node = createNode({
      params: { modelKey: 'deepseek', nested: { a: 1 } },
    });
    const workflow = createWorkflow([node]);
    const harness = createHarness({ node, workflow });

    duplicateWorkflowNode(harness.editor);

    const copied = harness.setNodeParams.mock.calls[0]?.[1];
    expect(copied).toEqual({ modelKey: 'deepseek', nested: { a: 1 } });
    expect(copied).not.toBe(node.params);
  });

  it('节点无参数时写入空对象，展示名缺省写 null', () => {
    const node = createNode({ displayName: null, params: null });
    const workflow = createWorkflow([node]);
    const harness = createHarness({ node, workflow });

    duplicateWorkflowNode(harness.editor);

    expect(harness.setNodeParams).toHaveBeenCalledExactlyOnceWith('llm_2', {});
    expect(harness.setNodeDisplayName).toHaveBeenCalledExactlyOnceWith(null);
  });

  it('缺少布局坐标时回退原点偏移', () => {
    const node = createNode();
    const harness = createHarness({ node, workflow: createWorkflow([node]) });

    duplicateWorkflowNode(harness.editor);

    expect(harness.addNode).toHaveBeenCalledExactlyOnceWith('Llm', {
      x: 96,
      y: 168,
    });
  });

  it('无可用节点或组件不存在时静默跳过', () => {
    const emptyHarness = createHarness({ workflow: createWorkflow([]) });
    duplicateWorkflowNode(emptyHarness.editor);
    expect(emptyHarness.addNode).not.toHaveBeenCalled();

    const node = createNode();
    const failedHarness = createHarness({
      node,
      workflow: createWorkflow([node]),
    });
    failedHarness.addNode.mockReturnValue('');
    duplicateWorkflowNode(failedHarness.editor);
    expect(failedHarness.setNodeParams).not.toHaveBeenCalled();
    expect(failedHarness.setNodeDisplayName).not.toHaveBeenCalled();
  });
});
