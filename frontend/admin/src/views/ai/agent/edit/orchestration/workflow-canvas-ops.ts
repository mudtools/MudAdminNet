import type {
  AiEdgeKind,
  AiWorkflowDsl,
  AiWorkflowLayoutItem,
  AiWorkflowNode,
} from '@mud/contracts/ai';

import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';
import type { Point } from './workflow-graph-model';

import { computeLayeredLayout, resolvePositions } from './workflow-graph-model';
import {
  defaultBranchCondition,
  defaultEdgeKind,
  NODE_WIDTH,
} from './workflow-node-style';

export function nextWorkflowNodeId(dsl: AiWorkflowDsl, type: string): string {
  const prefix = type.toLowerCase();
  let index = dsl.nodes.length + 1;
  let candidate = `${prefix}_${index}`;
  const existing = new Set(dsl.nodes.map((node) => node.nodeId));
  while (existing.has(candidate)) {
    index += 1;
    candidate = `${prefix}_${index}`;
  }
  return candidate;
}

export function setWorkflowPosition(
  dsl: AiWorkflowDsl,
  nodeId: string,
  position: Point,
): void {
  const layout: Record<string, AiWorkflowLayoutItem> = {
    ...(dsl.layout ?? {}),
  };
  layout[nodeId] = {
    x: Math.round(position.x),
    y: Math.round(position.y),
  };
  dsl.layout = layout;
}

export function applyWorkflowPositions(
  dsl: AiWorkflowDsl,
  positions: Record<string, Point>,
): void {
  const layout: Record<string, AiWorkflowLayoutItem> = {
    ...(dsl.layout ?? {}),
  };
  for (const [nodeId, position] of Object.entries(positions)) {
    layout[nodeId] = {
      x: Math.round(position.x),
      y: Math.round(position.y),
    };
  }
  dsl.layout = layout;
}

export function autoWorkflowLayout(dsl: AiWorkflowDsl): void {
  dsl.layout = computeLayeredLayout(dsl.nodes, dsl.edges);
}

/** 为尚未指定坐标的新节点挑选落点：优先源节点右侧，其次右下错开避免叠放 */
export function suggestNewNodePosition(
  dsl: AiWorkflowDsl,
  fromNodeId?: string,
): Point {
  const positions = resolvePositions(dsl.nodes, dsl.edges, dsl.layout);
  if (fromNodeId && positions[fromNodeId]) {
    const source = positions[fromNodeId];
    const childCount = dsl.edges.filter(
      (edge) => edge.from === fromNodeId,
    ).length;
    return {
      x: source.x + NODE_WIDTH + 110,
      y: source.y + (childCount > 0 ? childCount * 52 : 0),
    };
  }
  if (dsl.nodes.length > 0) {
    const values = Object.values(positions);
    const maxX = Math.max(...values.map((item) => item.x));
    const tailY = values
      .filter((item) => item.x === maxX)
      .map((item) => item.y);
    return {
      x: maxX,
      y: Math.max(...tailY) + 148,
    };
  }
  return { x: 48, y: 48 };
}

/** 画布端口连线：按起点节点类型自动推断边语义与初始条件，拒绝非法/重复连线 */
export function connectWorkflowNodes(
  dsl: AiWorkflowDsl,
  from: string,
  to: string,
): boolean {
  if (!from || !to || from === to) {
    return false;
  }
  const sourceNode = dsl.nodes.find((node) => node.nodeId === from);
  if (!sourceNode || !dsl.nodes.some((node) => node.nodeId === to)) {
    return false;
  }
  const kind: AiEdgeKind = defaultEdgeKind(sourceNode.type);
  const duplicated = dsl.edges.some(
    (edge) => edge.from === from && edge.to === to && edge.kind === kind,
  );
  if (duplicated) {
    return false;
  }
  const siblingConditions = dsl.edges
    .filter((edge) => edge.from === from && edge.kind === kind)
    .map((edge) => edge.condition);
  const condition =
    kind === 'branch'
      ? defaultBranchCondition(sourceNode.type, siblingConditions)
      : null;
  dsl.edges.push({
    from,
    to,
    kind,
    ...(condition ? { condition } : {}),
  });
  return true;
}

/** graph 模式尚未建图时兜底出空图，避免渲染层处处判空 */
export function ensureWorkflowDsl(
  form: { workflow: AiWorkflowDsl | null },
  schemaVersion: number,
): AiWorkflowDsl {
  if (!form.workflow) {
    form.workflow = { schemaVersion, nodes: [], edges: [] };
  }
  return form.workflow;
}

export function workflowVariablesOf(dsl: AiWorkflowDsl | null) {
  const variables = dsl?.variables ?? {};
  return Object.entries(variables).map(([key, variable]) => ({
    key,
    type: variable?.type,
  }));
}

export function workflowNodeOptions(dsl: AiWorkflowDsl | null) {
  return (dsl?.nodes ?? []).map((node) => ({
    label: `${node.name}（${node.nodeId}）`,
    value: node.nodeId,
  }));
}

export function warningSectionOf(field: string): string {
  if (field.startsWith('prompt.')) return 'runtime';
  if (field.startsWith('knowledge.')) return 'knowledge';
  if (field.startsWith('skills.')) return 'skills';
  return 'basic';
}

/** 复制节点：原点右下偏移落点，参数深拷贝，展示名沿用；无可用节点时静默跳过 */
export function duplicateWorkflowNode(
  editor: WorkflowEditorApi,
  node?: AiWorkflowNode,
): void {
  const current = node ?? editor.selectedNode.value;
  if (!current) {
    return;
  }
  const dsl = editor.workflow.value;
  const positions = resolvePositions(
    dsl?.nodes ?? [],
    dsl?.edges ?? [],
    dsl?.layout,
  );
  const origin = positions[current.nodeId] ?? { x: 80, y: 80 };
  const newId = editor.addNode(current.type, {
    x: origin.x + 48,
    y: origin.y + 120,
  });
  if (!newId) {
    return;
  }
  editor.setNodeParams(
    newId,
    current.params ? JSON.parse(JSON.stringify(current.params)) : {},
  );
  editor.setNodeDisplayName(current.displayName ?? null);
}

export function deleteWorkflowSelection(editor: WorkflowEditorApi): void {
  if (editor.selectedEdgeIndex.value >= 0) {
    editor.removeEdge(editor.selectedEdgeIndex.value);
    return;
  }
  const selected = editor.selectedNode.value;
  if (selected && selected.type !== 'Begin') {
    editor.removeNode(selected.nodeId);
  }
}

export function isTypingElement(target: EventTarget | null): boolean {
  const element = target as HTMLElement | null;
  if (!element?.tagName) return false;
  const tag = element.tagName.toLowerCase();
  return (
    tag === 'input' ||
    tag === 'textarea' ||
    tag === 'select' ||
    element.isContentEditable
  );
}
