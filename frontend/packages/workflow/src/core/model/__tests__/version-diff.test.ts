import type { ApprovalStep, BranchStep } from '../types.js';

import { describe, expect, it } from 'vitest';

import { createEmptyDocument } from '../types.js';
import { diffDocuments } from '../version-diff.js';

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
              },
      {
        kind: 'approval',
        id: 'b',
        name: '复审',
        permissionFlag: ['2'],
        collaborativeWay: 'or',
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

  it('关键扩展属性参与比较，JSON 对象键顺序变化不产生误报', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const step: ApprovalStep = {
      kind: 'approval',
      id: 'a',
      name: '审批',
      permissionFlag: ['role:1'],
      collaborativeWay: 'or',
      ext: { Custom: { a: 1, b: 2 }, timeout: 'PT1H' },
    };
    base.steps = [step];
    target.steps = [
      { ...step, ext: { timeout: 'PT1H', Custom: { b: 2, a: 1 } } },
    ];
    expect(diffDocuments(base, target).hasChanges).toBe(false);

    target.steps = [{ ...step, ext: { ...step.ext, timeout: 'PT2H' } }];
    const diff = diffDocuments(base, target);
    expect(diff.nodes[0]?.changes).toContainEqual({
      type: 'changed',
      label: '扩展属性：timeout',
      before: 'PT1H',
      after: 'PT2H',
    });
  });

  it('自动化完整动作参与比较，而非只比较动作数量', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const step: ApprovalStep = {
      kind: 'approval',
      id: 'auto',
      name: '自动化',
      nodeKind: 'automation',
      permissionFlag: [],
      collaborativeWay: 'or',
      automation: [
        {
          body: '{"a":1}',
          headers: { A: '1' },
          method: 'POST',
          type: 'http',
          url: '/hook',
        },
      ],
    };
    base.steps = [step];
    target.steps = [
      {
        ...step,
        automation: [
          {
            body: '{"a":2}',
            headers: { A: '1' },
            method: 'POST',
            type: 'http',
            url: '/hook',
          },
        ],
      },
    ];
    expect(
      diffDocuments(base, target).nodes[0]?.changes.map((item) => item.label),
    ).toContain('自动化动作');

    target.steps = [
      {
        ...step,
        automation: [
          {
            url: '/hook',
            type: 'http',
            method: 'POST',
            headers: { A: '1' },
            body: '{"a":1}',
          },
        ],
      },
    ];
    expect(diffDocuments(base, target).hasChanges).toBe(false);
  });

  it('节点监听器变化参与比较', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const step: ApprovalStep = {
      kind: 'approval',
      id: 'a',
      name: '审批',
      permissionFlag: [],
      collaborativeWay: 'or',
      listenerType: 'taskListener',
      listenerPath: 'com.demo.Listener',
    };
    base.steps = [step];
    target.steps = [{ ...step, listenerPath: 'com.demo.OtherListener' }];
    expect(
      diffDocuments(base, target).nodes[0]?.changes.map((item) => item.label),
    ).toContain('节点监听器');
  });

  it('节点事件与字段权限分别参与比较', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const step: ApprovalStep = {
      kind: 'approval',
      id: 'a',
      name: '审批',
      permissionFlag: [],
      collaborativeWay: 'or',
      event: {
        attachedToNodeCode: 'a',
        eventName: 'timer',
        eventType: 'TIMER_CATCH',
        interrupting: 'N',
      },
      ext: { FormFieldPermissionEnum: '{"amount":"hidden"}' },
    };
    base.steps = [step];
    target.steps = [
      {
        ...step,
        event: { ...(step.event ?? {}), interrupting: 'Y' },
        ext: { FormFieldPermissionEnum: '{"amount":"readonly"}' },
      },
    ];
    const labels = diffDocuments(base, target).nodes[0]?.changes.map(
      (item) => item.label,
    );
    expect(labels).toContain('节点事件：interrupting');
    expect(labels).toContain('字段权限');

    target.steps = [
      {
        ...step,
        ext: { FormFieldPermissionEnum: '{ "amount": "hidden" }' },
      },
    ];
    expect(diffDocuments(base, target).hasChanges).toBe(false);
  });

  it('规则赋值、网关类型与分支名称变化参与比较', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const branch: BranchStep = {
      kind: 'branch',
      id: 'd',
      gateway: 'serial',
      decision: true,
      name: '规则集',
      branches: [
        {
          id: 'r1',
          name: '规则1',
          condition: 'gt@@amount|1000',
          assignments: [{ variable: 'level', expression: '1' }],
          steps: [],
        },
        { id: 'else', name: 'else', condition: '', steps: [] },
      ],
    };
    base.steps = [branch];
    const [firstBranch, secondBranch] = branch.branches;
    if (!firstBranch || !secondBranch) {
      throw new Error('测试夹具缺少分支');
    }
    target.steps = [
      {
        ...branch,
        gateway: 'parallel',
        decision: false,
        branches: [
          {
            ...firstBranch,
            name: '大额规则',
            assignments: [{ variable: 'level', expression: '2' }],
          },
          secondBranch,
        ],
      },
    ];
    const labels = diffDocuments(base, target).branches.map(
      (item) => item.label,
    );
    expect(labels).toContain('网关类型变更');
    expect(labels).toContain('分支类型变更');
    expect(labels.some((label) => label.startsWith('分支名称变更'))).toBe(true);
    expect(labels.some((label) => label.startsWith('规则赋值变更'))).toBe(true);
  });

  it('精确表单版本、FormDesign 与业务描述符参与流程差异', () => {
    const base = docWith('V1');
    base.formBinding = { formId: '88', formVersionId: 'v1', kind: 'ONLINE' };
    base.formDesign = {
      formId: '88',
      formVersionId: 'v1',
      version: 1,
      status: 1,
      schema: '{"rule":[{"field":"amount"}]}',
    };
    const target = docWith('V1');
    target.formBinding = { formId: '88', formVersionId: 'v2', kind: 'ONLINE' };
    target.formDesign = {
      ...base.formDesign,
      formVersionId: 'v2',
      version: 2,
      schema: { rule: [{ field: 'amount', title: '金额' }] },
    };
    const labels = diffDocuments(base, target).flow.map((item) => item.label);
    expect(labels).toContain('表单');
    expect(labels).toContain('表单设计');

    target.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    target.startExt = {
      BusinessFormDescriptor: {
        schemaVersion: 1,
        engine: 'business-descriptor',
        route: '/workflow/leave',
        fields: [],
      },
    };
    expect(
      diffDocuments(base, target).flow.map((item) => item.label),
    ).toContain('业务表单描述符');
  });

  it('节点跟随绑定与显式无表单可区分，精确版本变化可识别', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const step: ApprovalStep = {
      kind: 'approval',
      id: 'a',
      name: '审批',
      permissionFlag: ['role:1'],
      collaborativeWay: 'or',
    };
    base.steps = [step];
    target.steps = [{ ...step, formBinding: null }];
    expect(diffDocuments(base, target).nodes[0]?.changes).toContainEqual({
      type: 'changed',
      label: '表单',
      before: '跟随流程表单',
      after: '无表单',
    });

    base.steps = [
      {
        ...step,
        formBinding: { formId: '88', formVersionId: 'v1', kind: 'ONLINE' },
      },
    ];
    target.steps = [
      {
        ...step,
        formBinding: { formId: '88', formVersionId: 'v2', kind: 'ONLINE' },
      },
    ];
    expect(diffDocuments(base, target).nodes[0]?.changes).toContainEqual({
      type: 'changed',
      label: '表单',
      before: '在线表单：88 / v1',
      after: '在线表单：88 / v2',
    });
  });

  it('损坏的自动化原文仍参与版本比较', () => {
    const base = docWith('V1');
    const target = docWith('V1');
    const step: ApprovalStep = {
      kind: 'approval',
      id: 'auto',
      name: '自动化',
      nodeKind: 'automation',
      permissionFlag: [],
      collaborativeWay: 'or',
      ext: { AutomationEnum: '[broken' },
    };
    base.steps = [step];
    target.steps = [{ ...step, ext: { AutomationEnum: '[broken-again' } }];
    expect(
      diffDocuments(base, target).nodes[0]?.changes.map((item) => item.label),
    ).toContain('自动化动作');
  });
});
