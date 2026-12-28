import type {
  AiWorkflowEdge,
  AiWorkflowNode,
  AiWorkflowVariable,
} from '@mud/contracts/ai';

/**
 * 变量插入器候选纯函数：分组标题与字段说明只产出 i18n key，由组件 t() 翻译，
 * 不产出中文字面量（check:i18n 同样扫描 .ts 字符串）。
 */

export interface VariableCandidateItem {
  label: string;
  insert: string;
  descriptionKey?: string;
}

export interface VariableCandidateGroup {
  key: string;
  label?: string;
  labelKey?: string;
  items: VariableCandidateItem[];
}

export interface VariableCandidateInput {
  nodeId: string;
  nodes: AiWorkflowNode[];
  edges: AiWorkflowEdge[];
  variables?: null | Record<string, AiWorkflowVariable>;
  inputMap?: unknown;
}

const MACRO_TYPES = new Set(['Loop', 'Parallel']);
const RESERVED_ALIAS_ROOTS = new Set(['index', 'item', 'now', 'sys']);
const ALIAS_PATTERN = /^[A-Za-z_][A-Za-z0-9_]{0,63}$/;

const SYS_FIELDS = [
  'query',
  'userName',
  'userId',
  'sessionId',
  'runKey',
  'agentId',
  'agentVersionId',
  'source',
] as const;

const NOW_FIELDS = [
  'year',
  'month',
  'day',
  'hour',
  'minute',
  'second',
] as const;

function pascal(value: string) {
  return value.charAt(0).toUpperCase() + value.slice(1);
}

/** 沿入边反向 BFS 求拓扑祖先集合（排除当前节点自身） */
export function collectAncestorIds(
  nodeId: string,
  edges: AiWorkflowEdge[],
): Set<string> {
  const incoming = new Map<string, string[]>();
  for (const edge of edges) {
    const list = incoming.get(edge.to) ?? [];
    list.push(edge.from);
    incoming.set(edge.to, list);
  }

  const visited = new Set<string>();
  const queue = [...(incoming.get(nodeId) ?? [])];
  while (queue.length > 0) {
    const current = queue.shift();
    if (current === undefined) {
      break;
    }
    if (current === nodeId || visited.has(current)) {
      continue;
    }
    visited.add(current);
    queue.push(...(incoming.get(current) ?? []));
  }
  return visited;
}

/** 沿 parentId 链向上查找 Loop / Parallel 宏祖先（带环保护） */
export function hasMacroAncestor(
  nodeId: string,
  nodes: AiWorkflowNode[],
): boolean {
  const byId = new Map(nodes.map((node) => [node.nodeId, node]));
  const seen = new Set<string>();
  let current = byId.get(nodeId);
  while (current?.parentId) {
    const parentId = current.parentId;
    if (seen.has(parentId)) {
      return false;
    }
    seen.add(parentId);
    const parent = byId.get(parentId);
    if (!parent) {
      return false;
    }
    if (MACRO_TYPES.has(parent.type)) {
      return true;
    }
    current = parent;
  }
  return false;
}

export function isValidInputAlias(alias: string) {
  return ALIAS_PATTERN.test(alias) && !RESERVED_ALIAS_ROOTS.has(alias);
}

function outputFieldsFor(node: AiWorkflowNode): string[] {
  const fields = [
    'content',
    'modelKey',
    'inputTokens',
    'outputTokens',
    'terminal',
  ];
  if (node.type === 'Retrieval') {
    fields.push('citations');
  }
  if (node.type === 'Tool' || node.type === 'Approval') {
    fields.push('toolCalls');
  }
  return fields;
}

export function buildVariableCandidateGroups(
  input: VariableCandidateInput,
): VariableCandidateGroup[] {
  const groups: VariableCandidateGroup[] = [];

  const aliases =
    input.inputMap &&
    typeof input.inputMap === 'object' &&
    !Array.isArray(input.inputMap)
      ? Object.keys(input.inputMap as Record<string, unknown>).filter((key) =>
          isValidInputAlias(key),
        )
      : [];
  if (aliases.length > 0) {
    groups.push({
      key: 'alias',
      labelKey: 'pages.ai.agent.paramVarGroupAlias',
      items: aliases.map((alias) => ({
        label: `${alias}.content`,
        insert: `{{${alias}.content}}`,
      })),
    });
  }

  const ancestors = collectAncestorIds(input.nodeId, input.edges);
  for (const node of input.nodes) {
    if (node.nodeId === input.nodeId || !ancestors.has(node.nodeId)) {
      continue;
    }
    const display = node.displayName || node.name || node.nodeId;
    groups.push({
      key: `node:${node.nodeId}`,
      label: `${display}（${node.nodeId}）`,
      items: outputFieldsFor(node).map((field) => ({
        label: field,
        insert: `{{${node.nodeId}.${field}}}`,
      })),
    });
  }

  const variableNames = Object.keys(input.variables ?? {}).filter(Boolean);
  if (variableNames.length > 0) {
    groups.push({
      key: 'global',
      labelKey: 'pages.ai.agent.paramVarGroupGlobal',
      items: variableNames.map((name) => ({
        label: name,
        insert: `{{${name}}}`,
      })),
    });
  }

  groups.push({
    key: 'sys',
    labelKey: 'pages.ai.agent.paramVarGroupSys',
    items: SYS_FIELDS.map((field) => ({
      label: `sys.${field}`,
      insert: `{{sys.${field}}}`,
      descriptionKey: `pages.ai.agent.paramVarSys${pascal(field)}`,
    })),
  });

  const timeItems: VariableCandidateItem[] = NOW_FIELDS.map((field) => ({
    label: `now.${field}`,
    insert: `{{now.${field}}}`,
    descriptionKey: `pages.ai.agent.paramVarNow${pascal(field)}`,
  }));
  if (hasMacroAncestor(input.nodeId, input.nodes)) {
    timeItems.push(
      {
        label: 'item',
        insert: '{{item}}',
        descriptionKey: 'pages.ai.agent.paramVarScopeItem',
      },
      {
        label: 'index',
        insert: '{{index}}',
        descriptionKey: 'pages.ai.agent.paramVarScopeIndex',
      },
    );
  }
  groups.push({
    key: 'time',
    labelKey: 'pages.ai.agent.paramVarGroupTime',
    items: timeItems,
  });

  return groups;
}

/** 光标处插入表达式；选区替换后光标落在插入文本末尾 */
export function insertAtCursor(
  source: string,
  insert: string,
  selectionStart?: number,
  selectionEnd?: number,
) {
  const text = source ?? '';
  const start = Math.max(
    0,
    Math.min(text.length, selectionStart ?? text.length),
  );
  const end = Math.max(start, Math.min(text.length, selectionEnd ?? start));
  const value = `${text.slice(0, start)}${insert}${text.slice(end)}`;
  return { value, cursor: start + insert.length };
}
