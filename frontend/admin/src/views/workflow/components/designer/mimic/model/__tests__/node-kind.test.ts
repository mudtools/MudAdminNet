import { describe, expect, it } from 'vitest';

import { parseDefinition } from '../parse';
import { serializeDocument } from '../serialize';
import { createEmptyDocument, createNodeStep } from '../types';

describe('节点种类与自动化扩展', () => {
  it('cc / recipient / automation 往返保持 nodeKind', () => {
    const doc = createEmptyDocument();
    doc.flowName = 'P2 流程';
    doc.flowCode = 'p2-flow';
    const cc = createNodeStep('cc');
    cc.permissionFlag = ['2'];
    const recipient = createNodeStep('recipient');
    recipient.permissionFlag = ['3'];
    const automation = createNodeStep('automation');
    automation.automation = [
      { key: 'auditResult', type: 'variable', value: 'auto' },
      {
        content: '已完成',
        type: 'message',
        userIds: '1,2',
      },
      {
        body: '{"id":"${businessId}"}',
        method: 'POST',
        type: 'http',
        url: 'https://example.com/hook',
      },
    ];
    doc.steps = [cc, recipient, automation];

    const parsed = parseDefinition(serializeDocument(doc));

    expect(
      parsed.steps.map((step) => step.kind === 'approval' && step.nodeKind),
    ).toEqual(['cc', 'recipient', 'automation']);
    const parsedAutomation = parsed.steps[2];
    if (parsedAutomation?.kind !== 'approval')
      throw new Error('自动化节点缺失');
    expect(parsedAutomation.automation).toHaveLength(3);
    expect(parsedAutomation.automation?.[1]).toMatchObject({
      content: '已完成',
      userIds: '1,2',
    });
  });

  it('自动化 JSON 不会被逗号拆分破坏', () => {
    const doc = createEmptyDocument();
    doc.flowName = '自动化';
    doc.flowCode = 'auto';
    const automation = createNodeStep('automation');
    automation.automation = [
      {
        content: '甲,乙',
        type: 'message',
        userIds: '1,2',
      },
    ];
    doc.steps = [automation];

    const def = serializeDocument(doc);
    const node = def.nodeList?.find((item) => item.nodeCode === automation.id);
    const ext = JSON.parse(node?.ext ?? '[]') as {
      code: string;
      value: string;
    }[];
    const raw = ext.find((item) => item.code === 'AutomationEnum')?.value ?? '';
    expect(() => JSON.parse(raw)).not.toThrow();
    expect(JSON.parse(raw)[0].content).toBe('甲,乙');
  });

  it('subProcess 往返保持 nodeKind 与配置项', () => {
    const doc = createEmptyDocument();
    doc.flowName = '子流程流程';
    doc.flowCode = 'sub-flow';
    const node = createNodeStep('subProcess');
    node.ext = {
      SubProcessCode: 'leave_sub',
      SubProcessVersionPolicy: 'fixed',
      SubProcessVersion: '1.0.0',
      SubProcessInput: 'childDays=leaveDays,childUser=initiator',
      SubProcessOutput: 'leaveResult=childResult',
      SubProcessCompleteRatio: '0.5',
    };
    doc.steps = [node];

    const def = serializeDocument(doc);
    const nodeJson = def.nodeList?.find((item) => item.nodeCode === node.id);
    const ext = JSON.parse(nodeJson?.ext ?? '[]') as {
      code: string;
      value: string;
    }[];
    expect(ext.find((item) => item.code === 'NodeKindEnum')?.value).toBe(
      'subProcess',
    );

    const parsed = parseDefinition(def);
    const step = parsed.steps[0];
    if (step?.kind !== 'approval') throw new Error('子流程节点缺失');
    expect(step.nodeKind).toBe('subProcess');
    const text = (key: string) => {
      const value = step.ext?.[key];
      return Array.isArray(value) ? value.join(',') : String(value ?? '');
    };
    expect(text('SubProcessCode')).toBe('leave_sub');
    expect(text('SubProcessVersionPolicy')).toBe('fixed');
    expect(text('SubProcessVersion')).toBe('1.0.0');
    // 映射值里的逗号不是数组拆分边界，往返后必须还原为同一文本
    expect(text('SubProcessInput')).toBe(
      'childDays=leaveDays,childUser=initiator',
    );
    expect(text('SubProcessOutput')).toBe('leaveResult=childResult');
    expect(text('SubProcessCompleteRatio')).toBe('0.5');
  });

  it('审批节点不写 NodeKindEnum', () => {
    const doc = createEmptyDocument();
    doc.flowName = '普通';
    doc.flowCode = 'plain';
    const step = createNodeStep('approval');
    step.permissionFlag = ['1'];
    doc.steps = [step];

    const def = serializeDocument(doc);
    const node = def.nodeList?.find((item) => item.nodeCode === step.id);
    expect(node?.ext ?? '[]').not.toContain('NodeKindEnum');
  });
});
