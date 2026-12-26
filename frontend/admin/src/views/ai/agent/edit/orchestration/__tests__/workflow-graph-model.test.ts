import { describe, expect, it } from 'vitest';

import {
  computeLayeredLayout,
  parseBranchCondition,
  resolvePositions,
  serializeBranchCondition,
} from '../workflow-graph-model';
import { defaultBranchCondition } from '../workflow-node-style';

describe('编排画布布局与条件序列化', () => {
  it('分层布局对环上节点也能稳定落位且坐标不重复', () => {
    const nodes = [
      { nodeId: 'a', name: 'A', type: 'Begin' },
      { nodeId: 'b', name: 'B', type: 'Condition' },
      { nodeId: 'c', name: 'C', type: 'Message' },
    ];
    const edges = [
      { from: 'a', to: 'b', kind: 'sequential' as const },
      { from: 'b', to: 'c', kind: 'branch' as const },
      { from: 'c', to: 'a', kind: 'sequential' as const },
    ];
    const layout = computeLayeredLayout(nodes, edges);
    expect(layout.a).toBeTruthy();
    expect(layout.b).toBeTruthy();
    expect(layout.c).toBeTruthy();
    expect(
      new Set(Object.values(layout).map((p) => `${p.x},${p.y}`)).size,
    ).toBe(3);
  });

  it('resolvePositions 优先使用 DSL layout 并为缺失节点补齐', () => {
    const nodes = [
      { nodeId: 'n1', name: 'N1', type: 'Begin' },
      { nodeId: 'n2', name: 'N2', type: 'Message' },
    ];
    const resolved = resolvePositions(
      nodes,
      [{ from: 'n1', to: 'n2', kind: 'sequential' }],
      { n2: { x: 900, y: 300 } },
    );
    expect(resolved.n2).toEqual({ x: 900, y: 300 });
    expect(resolved.n1).toBeTruthy();
  });

  it('Switch / Categorize / Scored 条件字符串与后端短语法互转', () => {
    expect(
      serializeBranchCondition('Switch', {
        isDefault: false,
        kind: 'eq',
        value: 'approved',
      }),
    ).toBe('eq "approved"');
    expect(
      serializeBranchCondition('Switch', {
        isDefault: false,
        kind: 'eq',
        value: '1',
      }),
    ).toBe('eq 1');
    expect(parseBranchCondition('Switch', 'eq "approved"')).toEqual({
      isDefault: false,
      kind: 'eq',
      value: 'approved',
    });
    expect(
      serializeBranchCondition('Categorize', {
        isDefault: false,
        kind: 'kw',
        value: 'refund',
      }),
    ).toBe('kw refund');
    expect(parseBranchCondition('Scored', 'band 20..')).toMatchObject({
      isDefault: false,
      kind: 'band',
      min: '20',
      max: '',
    });
    expect(
      serializeBranchCondition('Scored', {
        isDefault: false,
        kind: 'band',
        min: '20',
        max: '',
      }),
    ).toBe('band 20..');
    expect(parseBranchCondition('Condition', null)).toEqual({
      isDefault: true,
      kind: 'default',
    });
  });

  it('已有默认边时新建分支自动生成非空条件', () => {
    expect(defaultBranchCondition('Switch', [])).toBeNull();
    expect(defaultBranchCondition('Switch', [null])).toBe('eq "value2"');
    expect(defaultBranchCondition('Condition', [null])).toBe('true');
  });
});
