import { describe, expect, it } from 'vitest';

import { createEmptyDocument } from '../types';
import { validateDocument } from '../validate';

describe('validateDocument', () => {
  it('流程名称/编码为空与无审批节点', () => {
    const doc = createEmptyDocument();
    const issues = validateDocument(doc);
    const messages = issues.map((issue) => issue.message);
    expect(messages).toContain('流程名称不能为空');
    expect(messages).toContain('流程编码不能为空');
    expect(messages).toContain('流程尚未配置审批节点');
  });

  it('审批节点必须配置办理人、票签必须配置策略', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '经理',
        permissionFlag: [],
        collaborativeWay: 'vote',
        formCustom: 'N',
      },
    ];
    const issues = validateDocument(doc);
    expect(issues.some((issue) => issue.message.includes('未配置办理人'))).toBe(
      true,
    );
    expect(
      issues.some((issue) => issue.message.includes('必须配置票签策略')),
    ).toBe(true);
  });

  it('驳回目标必须存在且不能是自身', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '经理',
        permissionFlag: ['role:1'],
        collaborativeWay: 'or',
        rejectTo: 'a',
        formCustom: 'N',
      },
    ];
    const issues = validateDocument(doc);
    expect(issues.some((issue) => issue.message.includes('不能驳回自身'))).toBe(
      true,
    );
  });

  it('并行分支之后不允许继续插入步骤', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.steps = [
      {
        kind: 'branch',
        id: 'p',
        gateway: 'parallel',
        branches: [
          {
            id: 'b1',
            name: 'A',
            steps: [
              {
                kind: 'approval',
                id: 'x',
                name: '甲',
                permissionFlag: ['role:1'],
                collaborativeWay: 'or',
                formCustom: 'N',
              },
            ],
          },
          {
            id: 'b2',
            name: 'B',
            steps: [
              {
                kind: 'approval',
                id: 'y',
                name: '乙',
                permissionFlag: ['role:2'],
                collaborativeWay: 'or',
                formCustom: 'N',
              },
            ],
          },
        ],
      },
      {
        kind: 'approval',
        id: 'z',
        name: '归档',
        permissionFlag: ['role:3'],
        collaborativeWay: 'or',
        formCustom: 'N',
      },
    ];
    const issues = validateDocument(doc);
    expect(
      issues.some((issue) => issue.message.includes('之后不允许再插入步骤')),
    ).toBe(true);
  });
});
