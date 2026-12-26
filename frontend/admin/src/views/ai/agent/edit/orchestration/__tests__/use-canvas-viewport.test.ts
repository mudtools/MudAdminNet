import type { AiWorkflowDsl, AiWorkflowNode } from '@mud/contracts/ai';

import { ref } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { useCanvasViewport } from '../use-canvas-viewport';

function buildEditor(count: number, gap = 296) {
  const nodes: AiWorkflowNode[] = Array.from({ length: count }, (_, i) => ({
    nodeId: `n${i}`,
    name: `N${i}`,
    type: i === 0 ? 'Begin' : 'LLM',
  }));
  const workflow = ref<AiWorkflowDsl | null>({
    schemaVersion: 1,
    nodes,
    edges: nodes.slice(1).map((node, i) => ({
      from: `n${i}`,
      to: node.nodeId,
      kind: 'sequential',
    })),
    layout: Object.fromEntries(
      nodes.map((node, i) => [node.nodeId, { x: 48 + i * gap, y: 48 }]),
    ),
  });
  const editor = {
    addNode: vi.fn(),
    autoLayout: vi.fn(),
    clearSelection: vi.fn(),
    connectNodes: vi.fn(() => true),
    selectNode: vi.fn(),
    setNodePosition: vi.fn(),
    workflow,
  };
  return editor;
}

function createViewport(editor: ReturnType<typeof buildEditor>) {
  return useCanvasViewport(
    ref(undefined),
    editor as never,
    (key: string) => key,
  );
}

describe('画布视口缩放与小地图策略', () => {
  it('fitView 对稀疏小图放大倍率封顶为 1.2', () => {
    const view = createViewport(buildEditor(1));
    view.setViewportSize(1400, 900);
    view.fitView();
    expect(view.zoom.value).toBe(1.2);
  });

  it('fitView 对超宽链路缩放倍率保底为 0.75', () => {
    const view = createViewport(buildEditor(12));
    view.setViewportSize(800, 560);
    view.fitView();
    expect(view.zoom.value).toBe(0.75);
  });

  it('小地图默认仅在节点多于 6 个或节点越出视口时显示，并支持手动覆盖', () => {
    const compactEditor = buildEditor(4);
    const compactDsl = compactEditor.workflow.value;
    if (compactDsl) {
      compactDsl.layout = {
        n0: { x: 48, y: 48 },
        n1: { x: 344, y: 48 },
        n2: { x: 48, y: 208 },
        n3: { x: 344, y: 208 },
      };
    }
    const smallView = createViewport(compactEditor);
    smallView.fitView();
    expect(smallView.showMinimap.value).toBe(false);

    smallView.pan.x = -50_000;
    expect(smallView.showMinimap.value).toBe(true);
    smallView.fitView();
    expect(smallView.showMinimap.value).toBe(false);

    smallView.toggleMinimap();
    expect(smallView.showMinimap.value).toBe(true);
    smallView.toggleMinimap();
    expect(smallView.showMinimap.value).toBe(false);

    const denseView = createViewport(buildEditor(8));
    denseView.fitView();
    expect(denseView.showMinimap.value).toBe(true);
  });
});
