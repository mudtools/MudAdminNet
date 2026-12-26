import type {
  AiWorkflowEdge,
  AiWorkflowLayoutItem,
  AiWorkflowNode,
} from '@mud/contracts/ai';

import { NODE_HEIGHT, NODE_WIDTH } from './workflow-node-style';

const LAYER_GAP_X = 104;
const ROW_GAP_Y = 52;
const ORIGIN_X = 48;
const ORIGIN_Y = 48;

export interface Point {
  x: number;
  y: number;
}

export type BranchConditionForm =
  | { isDefault: false; kind: 'band'; max: string; min: string }
  | { isDefault: false; kind: 'eq' | 'expr' | 'kw'; value: string }
  | { isDefault: true; kind: 'default' };

export function parseBranchCondition(
  sourceType: string,
  condition?: null | string,
): BranchConditionForm {
  const raw = (condition ?? '').trim();
  if (!raw) {
    return { isDefault: true, kind: 'default' };
  }
  if (sourceType === 'Switch' && raw.startsWith('eq ')) {
    const literal = raw.slice(3).trim();
    try {
      const parsed = JSON.parse(literal);
      return {
        isDefault: false,
        kind: 'eq',
        value: typeof parsed === 'string' ? parsed : String(parsed),
      };
    } catch {
      return { isDefault: false, kind: 'eq', value: literal };
    }
  }
  if (sourceType === 'Categorize' && raw.startsWith('kw ')) {
    return { isDefault: false, kind: 'kw', value: raw.slice(3).trim() };
  }
  if (sourceType === 'Scored' && raw.startsWith('band ')) {
    const [min = '', max = ''] = raw.slice(5).split('..');
    return {
      isDefault: false,
      kind: 'band',
      min: min.trim(),
      max: max.trim(),
    };
  }
  return { isDefault: false, kind: 'expr', value: raw };
}

/** 把属性面板表单值序列化为后端 AiGateConditions 认可的字符串；null 表示默认边 */
export function serializeBranchCondition(
  sourceType: string,
  form: BranchConditionForm,
): null | string {
  if (form.isDefault) {
    return null;
  }
  if (form.kind === 'band') {
    const min = form.min.trim() || '0';
    return `band ${min}..${form.max.trim()}`;
  }
  const value = form.value.trim();
  if (!value) {
    return null;
  }
  if (sourceType === 'Switch' || form.kind === 'eq') {
    let literal: unknown = value;
    try {
      const parsed: unknown = JSON.parse(value);
      if (
        typeof parsed === 'string' ||
        typeof parsed === 'number' ||
        typeof parsed === 'boolean'
      ) {
        literal = parsed;
      }
    } catch {
      literal = value;
    }
    return `eq ${JSON.stringify(literal)}`;
  }
  if (sourceType === 'Categorize' || form.kind === 'kw') {
    return `kw ${value}`;
  }
  return value;
}

export function getEdgePath(
  x1: number,
  y1: number,
  x2: number,
  y2: number,
): string {
  const dx = Math.max(60, Math.abs(x2 - x1) * 0.5);
  return `M ${x1} ${y1} C ${x1 + dx} ${y1}, ${x2 - dx} ${y2}, ${x2} ${y2}`;
}

/** 分层 DAG 自动布局（Kahn 最长路分层 + 两轮重心排序减少交叉），只产坐标不改语义 */
export function computeLayeredLayout(
  nodes: AiWorkflowNode[],
  edges: AiWorkflowEdge[],
): Record<string, AiWorkflowLayoutItem> {
  const nodeIds = new Set(nodes.map((node) => node.nodeId));
  const outgoing = new Map<string, string[]>();
  const indegree = new Map<string, number>();
  const layer = new Map<string, number>();
  for (const node of nodes) {
    indegree.set(node.nodeId, 0);
    layer.set(node.nodeId, 0);
  }
  const uniquePairs = new Set<string>();
  for (const edge of edges) {
    if (
      !nodeIds.has(edge.from) ||
      !nodeIds.has(edge.to) ||
      edge.from === edge.to
    ) {
      continue;
    }
    const key = `${edge.from}→${edge.to}`;
    if (uniquePairs.has(key)) {
      continue;
    }
    uniquePairs.add(key);
    outgoing.set(edge.from, [...(outgoing.get(edge.from) ?? []), edge.to]);
    indegree.set(edge.to, (indegree.get(edge.to) ?? 0) + 1);
  }

  const queue = nodes
    .map((node) => node.nodeId)
    .filter((id) => (indegree.get(id) ?? 0) === 0);
  const visited = new Set<string>();
  for (let head = 0; head < queue.length; head += 1) {
    const current = queue[head];
    if (!current) {
      continue;
    }
    visited.add(current);
    for (const next of outgoing.get(current) ?? []) {
      layer.set(
        next,
        Math.max(layer.get(next) ?? 0, (layer.get(current) ?? 0) + 1),
      );
      indegree.set(next, (indegree.get(next) ?? 1) - 1);
      if (indegree.get(next) === 0) {
        queue.push(next);
      }
    }
  }

  let maxLayer = 0;
  for (const value of layer.values()) {
    maxLayer = Math.max(maxLayer, value);
  }
  for (const node of nodes) {
    if (!visited.has(node.nodeId)) {
      maxLayer += 1;
      layer.set(node.nodeId, maxLayer);
    }
  }

  const buckets = new Map<number, string[]>();
  for (const node of nodes) {
    const lv = layer.get(node.nodeId) ?? 0;
    buckets.set(lv, [...(buckets.get(lv) ?? []), node.nodeId]);
  }
  const layerKeys = [...buckets.keys()].sort((a, b) => a - b);
  const rank = new Map<string, number>();
  const syncRank = () => {
    for (const ids of buckets.values()) {
      ids.forEach((id, index) => rank.set(id, index));
    }
  };
  syncRank();
  for (let pass = 0; pass < 2; pass += 1) {
    for (const lv of layerKeys) {
      const ids = buckets.get(lv) ?? [];
      const score = (id: string) => {
        const neighbors = edges
          .filter((edge) =>
            pass % 2 === 0 ? edge.to === id : edge.from === id,
          )
          .map((edge) => (pass % 2 === 0 ? edge.from : edge.to))
          .filter(
            (other) => rank.has(other) && layer.get(other) !== layer.get(id),
          );
        if (neighbors.length === 0) {
          return rank.get(id) ?? 0;
        }
        return (
          neighbors.reduce((sum, other) => sum + (rank.get(other) ?? 0), 0) /
          neighbors.length
        );
      };
      ids.sort((a, b) => score(a) - score(b));
      syncRank();
    }
  }

  const rowUnit = NODE_HEIGHT + ROW_GAP_Y;
  const colUnit = NODE_WIDTH + LAYER_GAP_X;
  const maxRows = Math.max(
    1,
    ...[...buckets.values()].map((ids) => ids.length),
  );
  const columnHeight = (count: number) =>
    count * NODE_HEIGHT + Math.max(0, count - 1) * ROW_GAP_Y;
  const maxHeight = columnHeight(maxRows);
  const positions: Record<string, AiWorkflowLayoutItem> = {};
  for (const lv of layerKeys) {
    const ids = buckets.get(lv) ?? [];
    const startY = ORIGIN_Y + (maxHeight - columnHeight(ids.length)) / 2;
    ids.forEach((id, index) => {
      positions[id] = {
        x: Math.round(ORIGIN_X + lv * colUnit),
        y: Math.round(startY + index * rowUnit),
      };
    });
  }
  return positions;
}

/** 解析全部节点坐标：优先取 DSL layout，缺失坐标按分层布局补齐，不修改原对象 */
export function resolvePositions(
  nodes: AiWorkflowNode[],
  edges: AiWorkflowEdge[],
  layout?: null | Record<string, AiWorkflowLayoutItem>,
): Record<string, Point> {
  const fallback = computeLayeredLayout(nodes, edges);
  const result: Record<string, Point> = {};
  for (const node of nodes) {
    const item = layout?.[node.nodeId];
    const base = fallback[node.nodeId] ?? { x: ORIGIN_X, y: ORIGIN_Y };
    result[node.nodeId] = {
      x: typeof item?.x === 'number' ? item.x : (base.x ?? ORIGIN_X),
      y: typeof item?.y === 'number' ? item.y : (base.y ?? ORIGIN_Y),
    };
  }
  return result;
}
