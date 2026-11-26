import type { FlowDocument } from '../types.js';

import { describe, expect, it } from 'vitest';

import { createEmptyDocument } from '../types.js';
import { validateDocument } from '../validate.js';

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

  it('超时转办必须指定目标且未知策略不得自动放行', () => {
    for (const timeoutAction of ['transferTo:', 'transferTo:   ', 'unknown']) {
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
          formCustom: 'N',
          ext: { timeout: 'PT1H', timeoutAction },
        },
      ];
      expect(
        validateDocument(doc).some(
          (issue) =>
            issue.stepId === 'a' &&
            issue.field === 'timeoutAction' &&
            issue.level === 'error',
        ),
      ).toBe(true);
    }
  });

  it('节点在线表单必须与流程默认表单一致', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.formCustom = 'Y';
    doc.formPath = '100';
    doc.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '经理',
        permissionFlag: ['role:1'],
        collaborativeWay: 'or',
        formCustom: 'Y',
        formPath: '200',
      },
    ];
    expect(
      validateDocument(doc).some(
        (issue) =>
          issue.stepId === 'a' &&
          issue.field === 'formPath' &&
          issue.message.includes('只能使用一张在线表单'),
      ),
    ).toBe(true);
  });

  it('流程未绑定默认在线表单时节点不得单独引入', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.formCustom = 'N';
    doc.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '经理',
        permissionFlag: ['role:1'],
        collaborativeWay: 'or',
        formCustom: 'Y',
        formPath: '100',
      },
    ];
    expect(
      validateDocument(doc).some(
        (issue) =>
          issue.stepId === 'a' &&
          issue.field === 'formPath' &&
          issue.message.includes('流程未绑定默认在线表单'),
      ),
    ).toBe(true);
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

  it('子流程节点校验固定版本与映射格式', () => {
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

  it('连接器 HTTP 动作允许相对路径与空地址，直连必须为 HTTP(S) 绝对地址', () => {
    const doc = createEmptyDocument();
    doc.flowName = '自动化';
    doc.flowCode = 'automation';
    doc.steps = [
      {
        kind: 'approval',
        id: 'auto',
        name: '调用接口',
        nodeKind: 'automation',
        permissionFlag: [],
        collaborativeWay: 'or',
        automation: [
          { connectorCode: 'crm', method: 'POST', type: 'http', url: '/hook' },
          { connectorCode: 'crm', method: 'GET', type: 'http' },
        ],
      },
    ];
    expect(
      validateDocument(doc).filter((issue) => issue.level === 'error'),
    ).toHaveLength(0);

    const step = doc.steps[0] as Extract<
      (typeof doc.steps)[number],
      { kind: 'approval' }
    >;
    for (const url of ['', '/hook', 'ftp://example.com/hook', 'https://']) {
      step.automation = [{ method: 'GET', type: 'http', url }];
      expect(
        validateDocument(doc).some(
          (issue) => issue.field === 'automation' && issue.level === 'error',
        ),
      ).toBe(true);
    }
    step.automation = [
      { method: 'GET', type: 'http', url: 'https://example.com/hook' },
    ];
    expect(
      validateDocument(doc).filter((issue) => issue.level === 'error'),
    ).toHaveLength(0);
  });

  it('规则赋值校验真实表达式语法，并在字段目录可用时校验目标存在', () => {
    const doc = createEmptyDocument();
    doc.flowName = '规则集';
    doc.flowCode = 'decision-validation';
    doc.steps = [
      {
        kind: 'branch',
        id: 'd',
        gateway: 'serial',
        decision: true,
        branches: [
          {
            id: 'r1',
            name: '规则1',
            condition: 'gt@@amount|1000',
            assignments: [{ variable: 'level', expression: 'amount *' }],
            steps: [
              {
                kind: 'approval',
                id: 'a',
                name: '审批',
                permissionFlag: ['role:1'],
                collaborativeWay: 'or',
              },
            ],
          },
          { id: 'else', name: 'else', condition: '', steps: [] },
        ],
      },
    ];
    const messages = validateDocument(doc, { decisionFields: ['amount'] }).map(
      (issue) => issue.message,
    );
    expect(
      messages.some((message) => message.includes('目标字段不存在：level')),
    ).toBe(true);
    expect(messages.some((message) => message.includes('表达式错误'))).toBe(
      true,
    );

    const branch = doc.steps[0] as Extract<
      (typeof doc.steps)[number],
      { kind: 'branch' }
    >;
    const [firstBranch] = branch.branches;
    if (!firstBranch) {
      throw new Error('测试夹具缺少分支');
    }
    firstBranch.assignments = [
      { variable: 'amount', expression: '金额：#{amount * 2}' },
    ];
    expect(
      validateDocument(doc, { decisionFields: ['amount'] }).filter(
        (issue) => issue.level === 'error' && issue.field === 'assignments',
      ),
    ).toHaveLength(0);
  });
});
