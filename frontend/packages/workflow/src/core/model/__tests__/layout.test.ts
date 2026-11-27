import type { FlowDocument } from '../types.js';

/* eslint-disable @typescript-eslint/no-non-null-assertion -- 测试夹具已断言结构 */
import { describe, expect, it } from 'vitest';

import {
  branchEndCode,
  branchStartCode,
  buildCoordinateMap,
  edgeCoordinate,
  nodeCoordinate,
} from '../layout.js';
import { createEmptyDocument } from '../types.js';

describe('layout', () => {
  it('坐标格式与确定性', () => {
    expect(nodeCoordinate({ x: 600, y: 60 })).toBe('600,60');
    expect(edgeCoordinate({ x: 10, y: 20 }, { x: 30, y: 40 })).toBe(
      '10,20;30,40|20,30',
    );
  });

  it('同一文档多次生成结果一致', () => {
    const doc = createEmptyDocument();
    doc.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '审批',
        permissionFlag: ['role:1'],
        collaborativeWay: 'or',
      },
      {
        kind: 'branch',
        id: 'gw',
        gateway: 'serial',
        branches: [
          {
            id: 'b1',
            name: 'A',
            condition: '',
            steps: [
              {
                kind: 'approval',
                id: 'b',
                name: '分支审批',
                permissionFlag: ['role:2'],
                collaborativeWay: 'or',
              },
            ],
          },
          {
            id: 'b2',
            name: 'B',
            condition: '',
            steps: [],
          },
        ],
      },
    ];
    const first = [...buildCoordinateMap(doc).entries()];
    const second = [...buildCoordinateMap(doc).entries()];
    expect(first).toEqual(second);
    const map = new Map(first);
    expect(map.get('start')).toEqual({ x: 600, y: 60 });
    expect(map.get('apply')).toEqual({ x: 600, y: 180 });
    expect(map.get('a')).toEqual({ x: 600, y: 300 });
    expect(map.has(branchStartCode(doc.steps[1] as any))).toBe(true);
    expect(map.has(branchEndCode(doc.steps[1] as any))).toBe(true);
  });

  it('分支坐标左右展开且结束网关位于分支下方', () => {
    const doc: FlowDocument = createEmptyDocument();
    doc.steps = [
      {
        kind: 'branch',
        id: 'gw',
        gateway: 'serial',
        branches: [
          {
            id: 'b1',
            name: 'A',
            condition: '',
            steps: [
              {
                kind: 'approval',
                id: 'left',
                name: 'A',
                permissionFlag: ['role:1'],
                collaborativeWay: 'or',
              },
            ],
          },
          {
            id: 'b2',
            name: 'B',
            condition: '',
            steps: [
              {
                kind: 'approval',
                id: 'right',
                name: 'B',
                permissionFlag: ['role:2'],
                collaborativeWay: 'or',
              },
            ],
          },
        ],
      },
    ];
    const map = buildCoordinateMap(doc);
    const step = doc.steps[0]!;
    if (step.kind !== 'branch') return;
    const start = map.get(branchStartCode(step))!;
    const end = map.get(branchEndCode(step))!;
    expect(end.y).toBeGreaterThan(start.y);
    expect(map.get('left')!.x).toBeLessThan(map.get('right')!.x);
  });
});
