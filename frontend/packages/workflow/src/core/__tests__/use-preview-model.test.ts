import { describe, expect, it } from 'vitest';

import {
  branchStatus,
  buildPreviewRuntime,
  documentProgress,
} from '../use-preview-model.js';

const def = {
  nodeList: [
    { nodeType: 0, nodeCode: 'start', skipList: [] },
    { nodeType: 1, nodeCode: 'apply', status: 2, skipList: [] },
    { nodeType: 1, nodeCode: 'a', status: 2, skipList: [] },
    { nodeType: 1, nodeCode: 'b', status: 1, skipList: [] },
    { nodeType: 2, nodeCode: 'end', skipList: [] },
  ],
} as any;

const steps = [
  {
    kind: 'approval',
    id: 'a',
    name: 'A',
    permissionFlag: [],
    collaborativeWay: 'or',
  },
  {
    kind: 'branch',
    id: 'gw',
    gateway: 'serial',
    branches: [
      {
        id: 'b1',
        name: 'B1',
        condition: '',
        steps: [
          {
            kind: 'approval',
            id: 'b',
            name: 'B',
            permissionFlag: [],
            collaborativeWay: 'or',
          },
        ],
      },
    ],
  },
] as any;

describe('usePreviewModel', () => {
  it('按 nodeCode 合并状态与历史', () => {
    const runtime = buildPreviewRuntime(def, [
      { nodeCode: 'a', id: '1' } as any,
    ]);
    expect(runtime.nodes.get('a')?.status).toBe(2);
    expect(runtime.nodes.get('a')?.history).toHaveLength(1);
    expect(runtime.nodes.has('apply')).toBe(true);
  });

  it('分支状态取子节点聚合', () => {
    const runtime = buildPreviewRuntime(def);
    expect(branchStatus(steps[1].branches[0].steps, runtime)).toBe(1);
    expect(branchStatus([], runtime)).toBe(0);
  });

  it('进度统计全部执行节点（含非审批节点与分支）', () => {
    const runtime = buildPreviewRuntime(def);
    expect(documentProgress(steps, runtime)).toEqual({
      done: 1,
      running: 1,
      total: 2,
    });
  });

  it('进度包含抄送、办理、自动化与子流程节点', () => {
    const runtime = buildPreviewRuntime({
      nodeList: [
        { nodeType: 1, nodeCode: 'approval', status: 2, skipList: [] },
        { nodeType: 1, nodeCode: 'cc', status: 2, skipList: [] },
        { nodeType: 1, nodeCode: 'recipient', status: 1, skipList: [] },
        { nodeType: 1, nodeCode: 'automation', status: 0, skipList: [] },
        { nodeType: 1, nodeCode: 'subProcess', status: 2, skipList: [] },
        { nodeType: 2, nodeCode: 'gateway', status: 2, skipList: [] },
      ],
    } as any);
    const executionSteps = [
      'approval',
      'cc',
      'recipient',
      'automation',
      'subProcess',
    ].map((nodeKind) => ({
      kind: 'approval',
      id: nodeKind,
      nodeKind,
      name: nodeKind,
      permissionFlag: [],
      collaborativeWay: 'or',
    })) as any;
    expect(documentProgress(executionSteps, runtime)).toEqual({
      done: 3,
      running: 1,
      total: 5,
    });
  });
});
