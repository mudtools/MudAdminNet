import type { ApprovalStep, FlowDocument } from '../types.js';

/* eslint-disable @typescript-eslint/no-non-null-assertion -- 测试夹具已断言结构 */
import { describe, expect, it } from 'vitest';

import { parseDefinition } from '../parse.js';
import { serializeDocument } from '../serialize.js';
import { createEmptyDocument } from '../types.js';

function approval(
  id: string,
  name: string,
  permissionFlag: string[],
): FlowDocument['steps'][number] {
  return {
    kind: 'approval',
    id,
    name,
    permissionFlag,
    collaborativeWay: 'or',
  };
}

function documentWithNestedBranch(): FlowDocument {
  const doc = createEmptyDocument();
  doc.flowName = '嵌套流程';
  doc.flowCode = 'nested';
  doc.steps = [
    approval('a', '初审', ['role:1']),
    {
      kind: 'branch',
      id: 'outer',
      gateway: 'serial',
      startCode: 'outer',
      endCode: 'gw_outer_end',
      branches: [
        {
          id: 'outer__branch_0',
          name: '大额',
          condition: 'gt@@amount|1000',
          steps: [
            {
              kind: 'approval',
              id: 'c',
              name: '经理',
              permissionFlag: ['role:2'],
              collaborativeWay: 'vote',
              vote: { type: 'ratio', value: '60' },
            },
          ],
        },
        {
          id: 'outer__branch_1',
          name: '其他情况',
          condition: '',
          steps: [
            {
              kind: 'branch',
              id: 'inner',
              gateway: 'serial',
              startCode: 'inner',
              endCode: 'gw_inner_end',
              branches: [
                {
                  id: 'inner__branch_0',
                  name: '并行A',
                  condition: '',
                  steps: [approval('e', '财务', ['dept:9'])],
                },
                {
                  id: 'inner__branch_1',
                  name: '并行B',
                  condition: '',
                  steps: [approval('f', '法务', ['post:3'])],
                },
              ],
            },
          ],
        },
      ],
    },
    approval('g', '归档', ['role:8']),
  ];
  return doc;
}

function parallelAtEndDocument(): FlowDocument {
  const doc = createEmptyDocument();
  doc.flowName = '并行流程';
  doc.flowCode = 'parallel';
  doc.steps = [
    approval('a', '初审', ['role:1']),
    {
      kind: 'branch',
      id: 'p',
      gateway: 'parallel',
      startCode: 'p',
      endCode: 'end',
      branches: [
        {
          id: 'p__branch_0',
          name: '并行A',
          condition: '',
          steps: [approval('e', '财务', ['dept:9'])],
        },
        {
          id: 'p__branch_1',
          name: '并行B',
          condition: '',
          steps: [approval('f', '法务', ['post:3'])],
        },
      ],
    },
  ];
  return doc;
}

function decisionDocument(terminal = false): FlowDocument {
  const doc = createEmptyDocument();
  doc.flowName = '规则集流程';
  doc.flowCode = 'decision';
  doc.steps = [
    approval('a', '初审', ['role:1']),
    {
      kind: 'branch',
      id: 'd',
      gateway: 'serial',
      decision: true,
      name: '规则集',
      startCode: 'd',
      endCode: terminal ? 'end' : 'gw_d_end',
      branches: [
        {
          id: 'd__rule_0',
          name: '规则1',
          condition: 'gt@@amount|1000',
          assignments: [{ variable: 'level', expression: '#{amount * 2}' }],
          steps: [approval('m', '经理', ['role:2'])],
        },
        {
          id: 'd__rule_1',
          name: 'else',
          condition: '',
          assignments: [{ variable: 'level', expression: '${amount}' }],
          steps: [approval('n', '财务', ['role:3'])],
        },
      ],
    },
    ...(terminal ? [] : [approval('z', '归档', ['role:8'])]),
  ];
  return doc;
}

describe('serializeDocument 分支结构', () => {
  it('串行分支可嵌套并重新解析', () => {
    const doc = documentWithNestedBranch();
    const output = serializeDocument(doc);
    const again = parseDefinition(output);
    expect(again.steps).toEqual(doc.steps);
  });

  it('并行分支直接汇聚到结束节点，不生成汇聚网关', () => {
    const doc = parallelAtEndDocument();
    const output = serializeDocument(doc);

    expect(output.nodeList.some((node) => node.nodeCode === 'gw_p_end')).toBe(
      false,
    );
    const gateway = output.nodeList.find((node) => node.nodeCode === 'p')!;
    expect(gateway.skipList.map((skip) => skip.nextNodeCode)).toEqual([
      'e',
      'f',
    ]);
    // 每条分支的尾节点直接连到结束节点，满足后端“并行只能汇聚到 END”的约束
    expect(
      output.nodeList
        .find((node) => node.nodeCode === 'e')!
        .skipList.map((skip) => skip.nextNodeCode),
    ).toEqual(['end']);
    expect(
      output.nodeList
        .find((node) => node.nodeCode === 'f')!
        .skipList.map((skip) => skip.nextNodeCode),
    ).toEqual(['end']);

    expect(parseDefinition(output).steps).toEqual(doc.steps);
  });

  it('并行分支后继续流转时生成同类型汇聚网关', () => {
    const doc = createEmptyDocument();
    doc.flowName = '并行汇聚';
    doc.flowCode = 'parallel_join';
    doc.steps = [
      {
        kind: 'branch',
        id: 'p',
        gateway: 'parallel',
        startCode: 'p',
        endCode: 'gw_p_end',
        branches: [
          {
            id: 'p__branch_0',
            name: '并行A',
            condition: '',
            steps: [approval('e', '财务', ['dept:9'])],
          },
          {
            id: 'p__branch_1',
            name: '并行B',
            condition: '',
            steps: [approval('f', '法务', ['post:3'])],
          },
        ],
      },
      approval('g', '归档', ['role:8']),
    ];
    const output = serializeDocument(doc);
    const join = output.nodeList.find((node) => node.nodeCode === 'gw_p_end')!;
    expect(join.nodeType).toBe(4);
    expect(join.skipList.map((skip) => skip.nextNodeCode)).toEqual(['g']);
    expect(
      output.nodeList
        .find((node) => node.nodeCode === 'e')!
        .skipList.map((skip) => skip.nextNodeCode),
    ).toEqual(['gw_p_end']);
    expect(
      output.nodeList
        .find((node) => node.nodeCode === 'f')!
        .skipList.map((skip) => skip.nextNodeCode),
    ).toEqual(['gw_p_end']);

    expect(parseDefinition(output).steps).toEqual(doc.steps);
  });

  it('串行分支本身汇聚到结束节点时不再合成同名结束网关', () => {
    const doc = createEmptyDocument();
    doc.flowName = '串行到结束';
    doc.flowCode = 'serial_end';
    doc.steps = [
      {
        kind: 'branch',
        id: 's',
        gateway: 'serial',
        startCode: 's',
        endCode: 'end',
        branches: [
          {
            id: 's__branch_0',
            name: '大额',
            condition: 'gt@@amount|1000',
            steps: [approval('e', '财务', ['dept:9'])],
          },
          {
            id: 's__branch_1',
            name: '其他情况',
            condition: '',
            steps: [approval('f', '法务', ['post:3'])],
          },
        ],
      },
    ];
    const output = serializeDocument(doc);
    const codes = output.nodeList.map((node) => node.nodeCode);
    expect(codes.filter((code) => code === 'end')).toHaveLength(1);
    expect(codes).not.toContain('gw_s_end');
    expect(
      output.nodeList
        .find((node) => node.nodeCode === 'e')!
        .skipList.map((skip) => skip.nextNodeCode),
    ).toEqual(['end']);

    expect(parseDefinition(output).steps).toEqual(doc.steps);
  });

  it('规则集按规则顺序序列化并在合并网关后继续', () => {
    const doc = decisionDocument();
    const output = serializeDocument(doc);

    const decision = output.nodeList.find((node) => node.nodeCode === 'd')!;
    expect(decision.nodeType).toBe(1);
    const ext = JSON.parse(decision.ext!) as { code: string; value: string }[];
    expect(ext.find((item) => item.code === 'NodeKindEnum')?.value).toBe(
      'decision',
    );
    const rules = JSON.parse(
      ext.find((item) => item.code === 'DecisionEnum')!.value,
    ) as { target: string; then?: unknown; when?: string }[];
    expect(rules.map((rule) => rule.target)).toEqual(['m', 'n']);
    expect(
      output.nodeList
        .find((node) => node.nodeCode === 'n')!
        .skipList.map((skip) => skip.nextNodeCode),
    ).toEqual(['gw_d_end']);
    expect(rules[0]!.when).toBe('gt@@amount|1000');
    expect(rules[0]!.then).toEqual([
      { variable: 'level', expression: '#{amount * 2}' },
    ]);
    expect(rules[1]!.when).toBeUndefined();

    const merge = output.nodeList.find((node) => node.nodeCode === 'gw_d_end')!;
    expect(merge.nodeType).toBe(3);
    expect(merge.skipList.map((skip) => skip.nextNodeCode)).toEqual(['z']);

    expect(parseDefinition(output).steps).toEqual(doc.steps);
  });

  it('规则集直接汇聚到结束节点时不生成合并网关', () => {
    const doc = decisionDocument(true);
    const output = serializeDocument(doc);
    expect(output.nodeList.some((node) => node.nodeCode === 'gw_d_end')).toBe(
      false,
    );
    expect(parseDefinition(output).steps).toEqual(doc.steps);
  });

  it('办理人/表单/监听器/扩展属性/驳回目标往返保真', () => {
    const doc = createEmptyDocument();
    doc.flowName = '完整节点';
    doc.flowCode = 'full';
    doc.steps = [
      {
        ...(approval('a', '经理', ['role:2', 'dept:3']) as any),
        formBinding: { kind: 'BUSINESS', route: '/workflow/leave' },
        listenerType: 'taskListener',
        listenerPath: 'com.demo.LeaveListener',
        ext: { timeout: 'PT12H', ButtonPermissionEnum: ['back', 'file'] },
        rejectTo: 'apply',
      },
    ];
    const again = parseDefinition(serializeDocument(doc));
    expect(again.steps).toEqual(doc.steps);
  });

  it('开始与发起人节点监听器、事件和扩展配置往返保真', () => {
    const doc = createEmptyDocument();
    doc.flowCode = 'events';
    doc.flowName = '事件流程';
    doc.startExt = {
      eventTimezone: 'Asia/Shanghai',
      VariablesEnum: 'source=timer',
    };
    doc.startListenerType = 'startListener';
    doc.startListenerPath = 'com.demo.StartListener';
    doc.startEvent = {
      eventType: 'TIMER_START',
      eventName: 'daily',
    };
    doc.applicant.ext = { AllowSelfApprove: 'true' };
    doc.applicant.listenerType = 'taskListener';
    doc.applicant.listenerPath = 'com.demo.ApplyListener';

    const output = serializeDocument(doc);
    const again = parseDefinition(output);
    expect(again.startExt).toEqual(doc.startExt);
    expect(again.startListenerType).toBe(doc.startListenerType);
    expect(again.startListenerPath).toBe(doc.startListenerPath);
    expect(again.startEvent).toEqual(doc.startEvent);
    expect(again.applicant.ext).toEqual(doc.applicant.ext);
    expect(again.applicant.listenerType).toBe(doc.applicant.listenerType);
    expect(again.applicant.listenerPath).toBe(doc.applicant.listenerPath);
  });

  it('雪花 ID 按字符串原样回传，避免精度丢失', () => {
    const doc = createEmptyDocument();
    doc.id = '1866123456789012345';
    doc.flowCode = 'leave';
    doc.flowName = '请假';
    const output = serializeDocument(doc);
    expect(output.id).toBe('1866123456789012345');
  });

  it('发起页展示元数据（图标/主题色/说明）往返保真', () => {
    const doc = createEmptyDocument();
    doc.flowCode = 'display';
    doc.flowName = '展示元数据';
    doc.icon = 'mdi:file-word-outline';
    doc.color = '#2f6bff';
    doc.description = '用于请假场景';
    doc.steps = [approval('a', '审批', ['role:1'])];

    const output = serializeDocument(doc);
    expect(output.icon).toBe('mdi:file-word-outline');
    expect(output.color).toBe('#2f6bff');
    expect(output.description).toBe('用于请假场景');

    const parsed = parseDefinition(output as never);
    expect(parsed.icon).toBe('mdi:file-word-outline');
    expect(parsed.color).toBe('#2f6bff');
    expect(parsed.description).toBe('用于请假场景');
  });

  it('顺签序列化为 0@sequence', () => {
    const doc = createEmptyDocument();
    doc.flowCode = 'sequence';
    doc.flowName = '顺签';
    doc.steps = [
      {
        kind: 'approval',
        id: 's',
        name: '顺签节点',
        permissionFlag: ['role:1', 'role:2'],
        collaborativeWay: 'sequence',
      },
    ];
    const output = serializeDocument(doc);
    const node = output.nodeList.find((item) => item.nodeCode === 's')!;
    expect(node.nodeRatio).toBe('0@sequence');
  });

  it('票签表达式缺少前缀时补 spel@@', () => {
    const doc = createEmptyDocument();
    doc.flowCode = 'vote';
    doc.flowName = '票签';
    doc.steps = [
      {
        kind: 'approval',
        id: 'v',
        name: '票签节点',
        permissionFlag: ['role:1', 'role:2', 'role:3'],
        collaborativeWay: 'vote',
        vote: { type: 'expression', value: '#{#pass > 1}' },
      },
    ];
    const output = serializeDocument(doc);
    const node = output.nodeList.find((item) => item.nodeCode === 'v')!;
    expect(node.nodeRatio).toBe('spel@@#{#pass > 1}');
  });

  it('票签表达式保留已有前缀', () => {
    const doc = createEmptyDocument();
    doc.flowCode = 'vote';
    doc.flowName = '票签';
    doc.steps = [
      {
        kind: 'approval',
        id: 'v',
        name: '票签节点',
        permissionFlag: ['role:1', 'role:2', 'role:3'],
        collaborativeWay: 'vote',
        vote: { type: 'expression', value: 'default@@#{#pass > 1}' },
      },
    ];
    const output = serializeDocument(doc);
    const node = output.nodeList.find((item) => item.nodeCode === 'v')!;
    expect(node.nodeRatio).toBe('default@@#{#pass > 1}');
  });

  describe('结构化节点表单绑定', () => {
    it('跟随流程：节点不写 formBinding，定义级精确绑定独立保留', () => {
      const doc = createEmptyDocument();
      doc.flowCode = 'follow';
      doc.flowName = '跟随流程';
      doc.formBinding = { formId: '88', formVersionId: 'v3', kind: 'ONLINE' };
      doc.steps = [
        {
          kind: 'approval',
          id: 'a',
          name: '审批',
          permissionFlag: ['role:1'],
          collaborativeWay: 'or',
        },
      ];
      const output = serializeDocument(doc);
      const node = output.nodeList.find((item) => item.nodeCode === 'a')!;
      expect(node).not.toHaveProperty('formBinding');
      expect(node).not.toHaveProperty('formCustom');
      expect(node).not.toHaveProperty('formPath');
      expect(output.formBinding).toEqual(doc.formBinding);
      const applicant = output.nodeList.find(
        (item) => item.nodeCode === 'apply',
      )!;
      expect(applicant).not.toHaveProperty('formBinding');
    });

    it('显式在线绑定保留同一份精确表单版本', () => {
      const binding = {
        formId: '88',
        formVersionId: 'v3',
        kind: 'ONLINE' as const,
      };
      const doc = createEmptyDocument();
      doc.formBinding = binding;
      doc.steps = [
        {
          kind: 'approval',
          id: 'cc',
          name: '抄送',
          nodeKind: 'cc',
          permissionFlag: ['role:1'],
          collaborativeWay: 'or',
          formBinding: binding,
        },
      ];
      const node = serializeDocument(doc).nodeList.find(
        (item) => item.nodeCode === 'cc',
      )!;
      expect(node.formBinding).toEqual(binding);
    });

    it('业务绑定只写 route，显式无表单写 null', () => {
      const doc = createEmptyDocument();
      doc.steps = [
        {
          kind: 'approval',
          id: 'a',
          name: '审批',
          permissionFlag: ['role:1'],
          collaborativeWay: 'or',
          formBinding: { kind: 'BUSINESS', route: '/workflow/leave' },
        },
        {
          kind: 'approval',
          id: 'b',
          name: '无表单审批',
          permissionFlag: ['role:2'],
          collaborativeWay: 'or',
          formBinding: { kind: 'NONE' },
        },
      ];
      const output = serializeDocument(doc);
      expect(
        output.nodeList.find((item) => item.nodeCode === 'a')?.formBinding,
      ).toEqual({ kind: 'BUSINESS', route: '/workflow/leave' });
      expect(
        output.nodeList.find((item) => item.nodeCode === 'b')?.formBinding,
      ).toBeNull();
      for (const node of output.nodeList) {
        expect(node).not.toHaveProperty('formCustom');
        expect(node).not.toHaveProperty('formPath');
      }
    });

    it('序列化容忍缺失的定义级绑定，但拒绝非法节点级绑定', () => {
      const doc = createEmptyDocument();
      const invalid = { ...doc } as unknown as FlowDocument;
      delete (invalid as Partial<FlowDocument>).formBinding;
      expect(serializeDocument(invalid).formBinding).toBeNull();

      doc.steps = [
        {
          kind: 'approval',
          id: 'a',
          name: '审批',
          permissionFlag: ['role:1'],
          collaborativeWay: 'or',
          formBinding: {
            kind: 'ONLINE',
            formId: '88',
          } as unknown as ApprovalStep['formBinding'],
        },
      ];
      expect(() => serializeDocument(doc)).toThrow(/formVersionId/);
    });
  });
});
