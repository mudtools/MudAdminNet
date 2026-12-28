import type { AiWorkflowEdge, AiWorkflowNode } from '@mud/contracts/ai';

import { describe, expect, it } from 'vitest';

import {
  buildVariableCandidateGroups,
  collectAncestorIds,
  hasMacroAncestor,
  insertAtCursor,
  isValidInputAlias,
} from '../params/param-variable-options';

function node(nodeId: string, type = 'LLM', parentId?: string): AiWorkflowNode {
  return { nodeId, type, name: nodeId, parentId, params: {} } as AiWorkflowNode;
}

const nodes: AiWorkflowNode[] = [
  node('start', 'Begin'),
  node('upstreamLlm', 'LLM'),
  node('sibling', 'Tool'),
  node('self', 'LLM'),
  node('downstream', 'LLM'),
];

const edges: AiWorkflowEdge[] = [
  { from: 'start', to: 'upstreamLlm', kind: 'sequential' },
  { from: 'upstreamLlm', to: 'self', kind: 'sequential' },
  { from: 'self', to: 'downstream', kind: 'sequential' },
  { from: 'sibling', to: 'downstream', kind: 'sequential' },
];

describe('变量候选分组', () => {
  it('上游分组只包含拓扑祖先，排除自身、同级与下游', () => {
    expect([...collectAncestorIds('self', edges)].sort()).toEqual([
      'start',
      'upstreamLlm',
    ]);
    const groups = buildVariableCandidateGroups({
      nodeId: 'self',
      nodes,
      edges,
      variables: { topic: { type: 'string', default: '' } as never },
    });
    const nodeGroupKeys = groups
      .filter((group) => group.key.startsWith('node:'))
      .map((group) => group.key);
    expect(nodeGroupKeys).toEqual(['node:start', 'node:upstreamLlm']);
    expect(groups.some((group) => group.key === 'env')).toBe(false);
  });

  it('全局变量使用裸变量名，sys 提供 8 个字段且别名组排第一', () => {
    const groups = buildVariableCandidateGroups({
      nodeId: 'self',
      nodes,
      edges,
      variables: { topic: { type: 'string' } as never },
      inputMap: { userInput: 'upstreamLlm', sys: 'start', '1bad': 'start' },
    });
    expect(groups[0]).toMatchObject({ key: 'alias' });
    expect(groups[0]?.items).toEqual([
      { label: 'userInput.content', insert: '{{userInput.content}}' },
    ]);

    const global = groups.find((group) => group.key === 'global');
    expect(global?.items.map((item) => item.insert)).toEqual(['{{topic}}']);

    const sys = groups.find((group) => group.key === 'sys');
    expect(sys?.items.map((item) => item.insert)).toEqual([
      '{{sys.query}}',
      '{{sys.userName}}',
      '{{sys.userId}}',
      '{{sys.sessionId}}',
      '{{sys.runKey}}',
      '{{sys.agentId}}',
      '{{sys.agentVersionId}}',
      '{{sys.source}}',
    ]);
  });

  it('item / index 只在 Loop 或 Parallel 的 parentId 链下出现', () => {
    const macroNodes = [
      node('loop1', 'Loop'),
      node('wrap', 'Code', 'loop1'),
      node('child', 'LLM', 'wrap'),
      node('free', 'LLM'),
    ];
    const inside = buildVariableCandidateGroups({
      nodeId: 'child',
      nodes: macroNodes,
      edges: [],
    });
    const outside = buildVariableCandidateGroups({
      nodeId: 'free',
      nodes: macroNodes,
      edges: [],
    });
    const insertsOf = (groups: typeof inside) =>
      groups
        .find((group) => group.key === 'time')
        ?.items.map((item) => item.insert);

    expect(hasMacroAncestor('child', macroNodes)).toBe(true);
    expect(insertsOf(inside)).toContain('{{item}}');
    expect(insertsOf(inside)).toContain('{{index}}');
    expect(insertsOf(outside)).not.toContain('{{item}}');
    expect(insertsOf(outside)).not.toContain('{{index}}');
    expect(insertsOf(outside)).toContain('{{now.year}}');
  });

  it('别名合法性校验拒绝保留根与非标识符', () => {
    expect(isValidInputAlias('userInput')).toBe(true);
    expect(isValidInputAlias('_x1')).toBe(true);
    for (const bad of ['sys', 'now', 'item', 'index', '1bad', '', 'a-b']) {
      expect(isValidInputAlias(bad)).toBe(false);
    }
  });

  it('insertAtCursor 在光标处插入并替换选区，空文本插入完整表达式', () => {
    expect(insertAtCursor('abEFgh', '{{sys.query}}', 2, 4)).toEqual({
      value: 'ab{{sys.query}}gh',
      cursor: 2 + '{{sys.query}}'.length,
    });
    expect(insertAtCursor('', '{{node.content}}', 0, 0)).toEqual({
      value: '{{node.content}}',
      cursor: '{{node.content}}'.length,
    });
    expect(insertAtCursor('abc', '{{now.year}}', 1)).toEqual({
      value: 'a{{now.year}}bc',
      cursor: 1 + '{{now.year}}'.length,
    });
  });
});
