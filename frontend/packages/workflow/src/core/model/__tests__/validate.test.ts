import type { ConditionComparisonValue } from '../../condition-ast.js';
import type { WorkflowConditionOperator } from '../../form-field-descriptor.js';
import type { FlowDocument } from '../types.js';

import { describe, expect, it } from 'vitest';

import { serializeConditionAst } from '../../condition-ast.js';
import { deriveFieldDescriptor } from '../../form-field-descriptor.js';
import { createBranchStep, createEmptyDocument } from '../types.js';
import { validateDocument } from '../validation/index.js';

const amountField = deriveFieldDescriptor({
  field: 'amount',
  path: 'amount',
  title: '金额',
  type: 'inputNumber',
});

const leaveTypeField = deriveFieldDescriptor({
  field: 'leaveType',
  options: [
    { label: '年假', value: 'annual' },
    { label: '事假', value: 'personal', disabled: true },
  ],
  path: 'leaveType',
  title: '请假类型',
  type: 'radio',
});

function astCondition(
  field: string,
  operator: WorkflowConditionOperator,
  value: ConditionComparisonValue,
): string {
  return serializeConditionAst({ field, op: 'compare', operator, value });
}

function conditionDocument(condition: string): FlowDocument {
  const doc = createEmptyDocument();
  doc.flowName = '条件校验';
  doc.flowCode = 'condition-validation';
  doc.steps = [
    {
      kind: 'branch',
      id: 'branch',
      gateway: 'serial',
      branches: [
        {
          id: 'matched',
          name: '命中',
          condition,
          steps: [
            {
              kind: 'approval',
              id: 'approval',
              name: '审批',
              permissionFlag: ['role:1'],
              collaborativeWay: 'or',
            },
          ],
        },
        {
          id: 'else',
          name: '其他情况',
          condition: '',
          steps: [
            {
              kind: 'approval',
              id: 'fallback',
              name: '兜底',
              permissionFlag: ['role:2'],
              collaborativeWay: 'or',
            },
          ],
        },
      ],
    },
  ];
  return doc;
}

function conditionErrors(
  condition: string,
  fieldDescriptors = [amountField, leaveTypeField],
): string[] {
  return validateDocument(conditionDocument(condition), { fieldDescriptors })
    .filter((issue) => issue.level === 'error' && issue.field === 'condition')
    .map((issue) => issue.message);
}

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

  it('节点在线表单必须与流程默认精确表单版本一致', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.formBinding = { formId: '100', formVersionId: 'v1', kind: 'ONLINE' };
    doc.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '经理',
        permissionFlag: ['role:1'],
        collaborativeWay: 'or',
        formBinding: { formId: '100', formVersionId: 'v2', kind: 'ONLINE' },
      },
    ];
    expect(
      validateDocument(doc).some(
        (issue) =>
          issue.stepId === 'a' &&
          issue.field === 'formBinding' &&
          issue.message.includes('精确在线表单'),
      ),
    ).toBe(true);
  });

  it('流程未绑定默认在线表单时节点不得单独引入', () => {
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
        formBinding: { formId: '100', formVersionId: 'v1', kind: 'ONLINE' },
      },
    ];
    expect(
      validateDocument(doc).some(
        (issue) =>
          issue.stepId === 'a' &&
          issue.field === 'formBinding' &&
          issue.message.includes('流程未绑定默认在线表单'),
      ),
    ).toBe(true);
  });

  it('在线绑定缺少版本与业务绑定缺少路由均报错', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.formBinding = {
      kind: 'ONLINE',
      formId: '100',
    } as unknown as FlowDocument['formBinding'];
    expect(
      validateDocument(doc).some(
        (issue) =>
          issue.field === 'formBinding' &&
          issue.message.includes('formVersionId'),
      ),
    ).toBe(true);

    doc.formBinding = { kind: 'BUSINESS', route: '' };
    expect(
      validateDocument(doc).some(
        (issue) =>
          issue.field === 'formBinding' && issue.message.includes('route'),
      ),
    ).toBe(true);
  });

  it('节点 undefined 跟随默认，null 显式无表单，均不产生绑定错误', () => {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    doc.steps = [
      {
        kind: 'approval',
        id: 'a',
        name: '跟随',
        permissionFlag: ['role:1'],
        collaborativeWay: 'or',
      },
      {
        kind: 'approval',
        id: 'b',
        name: '无表单',
        permissionFlag: ['role:2'],
        collaborativeWay: 'or',
        formBinding: null,
      },
    ];
    // 缺描述符仅产 blocking warning，绑定本身无 error。
    expect(
      validateDocument(doc).filter(
        (issue) => issue.level === 'error' && issue.field === 'formBinding',
      ),
    ).toEqual([]);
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

  it('AST 校验表单字段、静态选项与显式系统变量类型', () => {
    expect(
      conditionErrors(astCondition('formData.amount', 'gt', 1000)),
    ).toEqual([]);
    expect(
      conditionErrors(astCondition('formData.leaveType', 'eq', 'annual')),
    ).toEqual([]);
    expect(
      conditionErrors(
        astCondition('formData.leaveType', 'eq', 'personal'),
      ).join(''),
    ).toContain('不在有效静态选项');
    expect(
      conditionErrors(astCondition('formData.missing', 'eq', 'x')).join(''),
    ).toContain('字段未声明');
    expect(conditionErrors(astCondition('initiator', 'gt', 1))).toEqual([]);
    expect(
      conditionErrors(astCondition('initiator', 'eq', '1')).join(''),
    ).toContain('比较值类型或形状不匹配');
    expect(conditionErrors(astCondition('businessId', 'eq', 'B1'))).toEqual([]);
    expect(
      conditionErrors(astCondition('businessId', 'eq', 1)).join(''),
    ).toContain('比较值类型或形状不匹配');
    expect(
      conditionErrors(astCondition('applicantUserId', 'eq', '1')).join(''),
    ).toContain('系统变量不存在');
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
    const messages = validateDocument(doc, {
      fieldDescriptors: [amountField],
    }).map((issue) => issue.message);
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
      validateDocument(doc, { fieldDescriptors: [amountField] }).filter(
        (issue) => issue.level === 'error' && issue.field === 'assignments',
      ),
    ).toHaveLength(0);
  });

  it('新建互斥网关默认一条待填条件与一条其他情况', () => {
    const step = createBranchStep('serial');
    expect(step.branches[0]?.condition).toBe('eq@@|');
    expect(
      step.branches.filter((branch) => !(branch.condition ?? '').trim()),
    ).toHaveLength(1);
  });

  it('互斥网关多条默认条件时提示只允许保留一条', () => {
    const doc = conditionDocument('gt@@amount|1000');
    const step = doc.steps[0];
    if (step?.kind !== 'branch') {
      throw new Error('测试夹具缺少分支');
    }
    step.branches.push({
      id: 'else2',
      name: '其他情况2',
      condition: '',
      steps: [
        {
          kind: 'approval',
          id: 'fallback2',
          name: '兜底2',
          permissionFlag: ['role:3'],
          collaborativeWay: 'or',
        },
      ],
    });

    const messages = validateDocument(doc).map((issue) => issue.message);
    expect(messages.some((message) => message.includes('只允许保留一条'))).toBe(
      true,
    );
  });
});

describe('业务表单描述符问题分级', () => {
  function businessDocument(): FlowDocument {
    const doc = createEmptyDocument();
    doc.flowName = '请假';
    doc.flowCode = 'leave';
    doc.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    return doc;
  }

  it('缺描述符产 blocking warning 并携带引导锚点与动作', () => {
    const issues = validateDocument(businessDocument());
    const issue = issues.find(
      (item) => item.level === 'warning' && item.field === 'formBinding',
    );
    expect(issue?.blocking).toBe(true);
    expect(issue?.anchor).toBe('form');
    expect(issue?.action).toBe('goto-business-descriptor');
    expect(issues.some((item) => item.level === 'error')).toBe(false);
  });

  it('route 未登记产非阻断 warning', () => {
    const issues = validateDocument(businessDocument(), {
      routeRegistered: false,
    });
    const issue = issues.find((item) =>
      item.message.includes('未在共享清单登记'),
    );
    expect(issue?.level).toBe('warning');
    expect(issue?.blocking ?? false).toBe(false);
    expect(issue?.anchor).toBe('basic');

    const registered = validateDocument(businessDocument(), {
      routeRegistered: true,
    });
    expect(
      registered.some((item) => item.message.includes('未在共享清单登记')),
    ).toBe(false);
  });

  it('空 fields 提示尚未声明字段，且与条件引用错误区分', () => {
    const doc = businessDocument();
    doc.startExt = {
      BusinessFormDescriptor: {
        schemaVersion: 1,
        engine: 'business-descriptor',
        route: '/workflow/leave',
        fields: [],
      },
    };
    const messages = validateDocument(doc, { fieldDescriptors: [] }).map(
      (issue) => issue.message,
    );
    expect(
      messages.some((message) => message.includes('尚未声明任何字段')),
    ).toBe(true);

    const withCondition = conditionDocument(
      astCondition('formData.leaveDays', 'eq', 3),
    );
    withCondition.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    const errors = validateDocument(withCondition, { fieldDescriptors: [] })
      .filter((issue) => issue.level === 'error' && issue.field === 'condition')
      .map((issue) => issue.message);
    expect(errors.join('')).toContain('字段未声明');
  });

  it('存储态 route 与绑定不一致报 error', () => {
    const doc = businessDocument();
    doc.startExt = {
      BusinessFormDescriptor: {
        schemaVersion: 1,
        engine: 'business-descriptor',
        route: '/other',
        fields: [amountField],
      },
    };
    const errors = validateDocument(doc)
      .filter((issue) => issue.level === 'error')
      .map((issue) => issue.message);
    expect(errors.join('')).toContain('route 与流程绑定不一致');
  });

  it('字段目录三态：未就绪降级、就绪为空报错、就绪非空正常', () => {
    const missingField = deriveFieldDescriptor({
      field: 'missing',
      path: 'missing',
      title: '缺失字段',
      type: 'input',
    });
    const doc = conditionDocument(astCondition('formData.missing', 'eq', 'x'));
    const fieldErrors = (issues: ReturnType<typeof validateDocument>) =>
      issues.filter(
        (issue) => issue.level === 'error' && issue.field === 'condition',
      );

    // 未就绪（undefined）：字段相关校验整体降级，不误报
    expect(fieldErrors(validateDocument(doc))).toHaveLength(0);
    // 就绪且为空（[]）：引用任何字段都必须报「字段未声明」
    expect(
      fieldErrors(validateDocument(doc, { fieldDescriptors: [] }))
        .map((issue) => issue.message)
        .join(''),
    ).toContain('字段未声明');
    // 就绪且含目标字段：不再报「字段未声明」
    expect(
      fieldErrors(
        validateDocument(doc, { fieldDescriptors: [missingField] }),
      ).map((issue) => issue.message),
    ).not.toContain('字段未声明：formData.missing');
  });

  it('业务表单缺描述符时字段条件降级，仅保留软拦截 warning', () => {
    const doc = conditionDocument(astCondition('formData.leaveDays', 'eq', 3));
    doc.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    const issues = validateDocument(doc);
    expect(
      issues.some(
        (issue) => issue.level === 'error' && issue.field === 'condition',
      ),
    ).toBe(false);
    expect(
      issues.some(
        (issue) => issue.level === 'warning' && issue.blocking === true,
      ),
    ).toBe(true);
  });
});
