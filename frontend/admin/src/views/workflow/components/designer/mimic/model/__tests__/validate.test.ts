import type { FlowDocument } from '../types';

import { describe, expect, it } from 'vitest';

import { createEmptyDocument } from '../types';
import { validateDocument } from '../validate';

function parallelThenApproval(endCode?: string): FlowDocument {
  const doc = createEmptyDocument();
  doc.flowName = '请假';
  doc.flowCode = 'leave';
  doc.steps = [
    {
      kind: 'branch',
      id: 'p',
      gateway: 'parallel',
      endCode,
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
  return doc;
}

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

  it('并行分支经汇聚网关后可继续插入步骤', () => {
    const issues = validateDocument(parallelThenApproval());
    expect(issues.filter((issue) => issue.level === 'error')).toHaveLength(0);
  });

  it('直接汇聚到结束节点的分支块之后不允许插入步骤', () => {
    const issues = validateDocument(parallelThenApproval('end'));
    expect(
      issues.some((issue) => issue.message.includes('其后不能再插入步骤')),
    ).toBe(true);
  });

  it('并行分支可嵌套在条件分支内', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.steps = [
      {
        kind: 'branch',
        id: 's',
        gateway: 'serial',
        branches: [
          {
            id: 'b1',
            name: '大额',
            condition: 'gt@@amount|1000',
            steps: [
              {
                kind: 'branch',
                id: 'p',
                gateway: 'parallel',
                branches: [
                  {
                    id: 'p1',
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
                    id: 'p2',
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
            ],
          },
          {
            id: 'b2',
            name: '其他情况',
            condition: '',
            steps: [
              {
                kind: 'approval',
                id: 'z',
                name: '丙',
                permissionFlag: ['role:3'],
                collaborativeWay: 'or',
                formCustom: 'N',
              },
            ],
          },
        ],
      },
    ];
    const issues = validateDocument(doc);
    expect(issues.filter((issue) => issue.level === 'error')).toHaveLength(0);
  });

  it('节点编码不能与开始/结束节点重复', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.steps = [
      {
        kind: 'approval',
        id: 'end',
        name: '经理',
        permissionFlag: ['role:1'],
        collaborativeWay: 'or',
        formCustom: 'N',
      },
    ];
    const issues = validateDocument(doc);
    expect(issues.some((issue) => issue.message === '节点编码重复：end')).toBe(
      true,
    );
  });

  it('子流程节点不要求办理人，但必须配置子流程编码', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.steps = [
      {
        kind: 'approval',
        id: 'sub',
        name: '调用子流程',
        nodeKind: 'subProcess',
        permissionFlag: [],
        collaborativeWay: 'or',
        formCustom: '',
        ext: {},
      },
    ];
    const issues = validateDocument(doc);
    expect(
      issues.some(
        (issue) =>
          issue.stepId === 'sub' &&
          issue.message === '子流程节点「调用子流程」必须选择子流程',
      ),
    ).toBe(true);
    expect(
      issues.some(
        (issue) => issue.stepId === 'sub' && issue.field === 'permissionFlag',
      ),
    ).toBe(false);
  });

  it('子流程节点校验固定版本、完成比例与映射格式', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.steps = [
      {
        kind: 'approval',
        id: 'sub',
        name: '调用子流程',
        nodeKind: 'subProcess',
        permissionFlag: [],
        collaborativeWay: 'or',
        formCustom: '',
        ext: {
          SubProcessCode: 'leave_sub',
          SubProcessVersionPolicy: 'fixed',
          SubProcessCompleteRatio: '1.5',
          SubProcessInput: 'childDays:leaveDays',
        },
      },
    ];
    const messages = validateDocument(doc)
      .filter((issue) => issue.stepId === 'sub')
      .map((issue) => issue.message);
    expect(messages).toContain(
      '子流程节点「调用子流程」固定版本策略必须填写版本号',
    );
    expect(messages).toContain(
      '子流程节点「调用子流程」完成比例必须在 0~1 之间',
    );
    expect(
      messages.some((message) =>
        message.startsWith('子流程节点「调用子流程」输入映射格式错误'),
      ),
    ).toBe(true);
  });

  it('子流程节点配置完整时无错误', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.steps = [
      {
        kind: 'approval',
        id: 'sub',
        name: '调用子流程',
        nodeKind: 'subProcess',
        permissionFlag: [],
        collaborativeWay: 'or',
        formCustom: '',
        ext: {
          SubProcessCode: 'leave_sub',
          SubProcessVersionPolicy: 'latest',
          SubProcessInput: 'childDays=leaveDays',
          SubProcessOutput: 'leaveResult=childResult',
          SubProcessCompleteRatio: '0.5',
        },
      },
    ];
    const issues = validateDocument(doc);
    expect(
      issues.filter(
        (issue) => issue.level === 'error' && issue.stepId === 'sub',
      ),
    ).toHaveLength(0);
  });

  it('规则集缺少 else、else 不在末尾、赋值缺字段时报错', () => {
    const doc = createEmptyDocument();
    doc.flowName = '规则集';
    doc.flowCode = 'decision';
    doc.steps = [
      {
        kind: 'branch',
        id: 'd',
        gateway: 'serial',
        decision: true,
        name: '规则集',
        branches: [
          {
            id: 'd__rule_0',
            name: '规则1',
            condition: 'gt@@amount|1000',
            assignments: [{ variable: '', expression: '' }],
            steps: [
              {
                kind: 'approval',
                id: 'm',
                name: '经理',
                permissionFlag: ['role:2'],
                collaborativeWay: 'or',
                formCustom: 'N',
              },
            ],
          },
          {
            id: 'd__rule_1',
            name: '规则2',
            condition: 'gt@@amount|500',
            steps: [
              {
                kind: 'approval',
                id: 'n',
                name: '财务',
                permissionFlag: ['role:3'],
                collaborativeWay: 'or',
                formCustom: 'N',
              },
            ],
          },
        ],
      },
    ];
    const messages = validateDocument(doc).map((issue) => issue.message);
    expect(messages).toContain(
      '规则集「规则集」必须且只能配置一条 else 规则（条件留空）',
    );
    expect(messages).toContain(
      '规则集「规则集」第 1 条规则第 1 个赋值缺少变量名',
    );
    expect(messages).toContain(
      '规则集「规则集」第 1 条规则第 1 个赋值缺少表达式',
    );
  });

  it('规则集 else 有且居末、赋值完整时无错误', () => {
    const doc = createEmptyDocument();
    doc.flowName = '规则集';
    doc.flowCode = 'decision';
    doc.steps = [
      {
        kind: 'branch',
        id: 'd',
        gateway: 'serial',
        decision: true,
        branches: [
          {
            id: 'd__rule_0',
            name: '规则1',
            condition: 'gt@@amount|1000',
            assignments: [{ variable: 'level', expression: '1' }],
            steps: [
              {
                kind: 'approval',
                id: 'm',
                name: '经理',
                permissionFlag: ['role:2'],
                collaborativeWay: 'or',
                formCustom: 'N',
              },
            ],
          },
          {
            id: 'd__rule_1',
            name: 'else',
            condition: '',
            steps: [
              {
                kind: 'approval',
                id: 'n',
                name: '财务',
                permissionFlag: ['role:3'],
                collaborativeWay: 'or',
                formCustom: 'N',
              },
            ],
          },
        ],
      },
    ];
    const errors = validateDocument(doc).filter(
      (issue) => issue.level === 'error',
    );
    expect(errors).toHaveLength(0);
  });
});
