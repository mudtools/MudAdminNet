import { describe, expect, it } from 'vitest';

import { createEmptyDocument } from '../types';
import { diffDocuments } from '../version-diff';

function docWith(name: string) {
  const doc = createEmptyDocument();
  doc.flowName = name;
  doc.flowCode = 'diff-flow';
  return doc;
}

describe('版本结构对比', () => {
  it('识别新增与删除节点', () => {
    const base = docWith('V1');
    base.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '初审',
        permissionFlag: ['1'],
        collaborativeWay: 'or',
        formCustom: 'N',
      },
    ];
    const target = docWith('V2');
    target.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '初审',
        permissionFlag: ['1'],
        collaborativeWay: 'or',
        formCustom: 'N',
      },
      {
        kind: 'approval',
        id: 'b',
        name: '复审',
        permissionFlag: ['2'],
        collaborativeWay: 'or',
        formCustom: 'N',
      },
    ];

    const diff = diffDocuments(base, target);

    expect(diff.hasChanges).toBe(true);
    expect(diff.flow.some((entry) => entry.label === '流程名称')).toBe(true);
    expect(diff.nodes).toHaveLength(1);
    expect(diff.nodes[0]).toMatchObject({ id: 'b', status: 'added' });
  });

  it('识别节点字段修改', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const step = {
      kind: 'approval' as const,
      id: 'a',
      name: '初审',
      permissionFlag: ['1'],
      collaborativeWay: 'or' as const,
      formCustom: 'N' as const,
    };
    base.steps = [step];
    target.steps = [{ ...step, permissionFlag: ['2'], name: '初审（改）' }];

    const diff = diffDocuments(base, target);

    expect(diff.flow).toHaveLength(0);
    expect(diff.nodes[0]?.status).toBe('modified');
    expect(diff.nodes[0]?.changes.map((item) => item.label)).toEqual([
      '名称',
      '办理人',
    ]);
  });

  it('识别分支条件变更', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const branch = (condition: string) => ({
      kind: 'branch' as const,
      id: 'gw',
      gateway: 'serial' as const,
      branches: [
        { id: 'b0', name: '分支1', condition, steps: [] },
        { id: 'b1', name: '其他', condition: '', steps: [] },
      ],
    });
    base.steps = [branch('gt@@amount|1000')];
    target.steps = [branch('gt@@amount|2000')];

    const diff = diffDocuments(base, target);

    expect(diff.branches).toHaveLength(1);
    expect(diff.branches[0]).toMatchObject({
      after: 'gt@@amount|2000',
      before: 'gt@@amount|1000',
      type: 'changed',
    });
  });

  it('无差异时 hasChanges 为 false', () => {
    const base = docWith('V1');
    const target = docWith('V1');

    expect(diffDocuments(base, target).hasChanges).toBe(false);
  });
});
