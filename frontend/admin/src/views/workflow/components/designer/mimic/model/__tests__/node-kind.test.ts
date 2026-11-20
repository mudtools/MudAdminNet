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

    expect(parsed.steps.map((step) => step.kind === 'approval' && step.nodeKind)).toEqual([
      'cc',
      'recipient',
      'automation',
    ]);
    const parsedAutomation = parsed.steps[2];
    if (parsedAutomation?.kind !== 'approval') throw new Error('自动化节点缺失');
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
    const ext = JSON.parse(node?.ext ?? '[]') as { code: string; value: string }[];
    const raw = ext.find((item) => item.code === 'AutomationEnum')?.value ?? '';
    expect(() => JSON.parse(raw)).not.toThrow();
    expect(JSON.parse(raw)[0].content).toBe('甲,乙');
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
