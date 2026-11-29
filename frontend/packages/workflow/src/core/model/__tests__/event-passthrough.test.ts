import type { DefJson } from '@mud/contracts/workflow';

import { describe, expect, it } from 'vitest';

import { mergeNodeEvents, pickNodeEvent } from '../../property-format.js';
import { parseDefinition } from '../parse.js';
import { serializeDocument } from '../serialize.js';
import { createEmptyDocument } from '../types.js';

/** 最小可解析定义：start → apply → manager(带事件) → end */
function definitionWithTimerBoundary(): DefJson {
  return {
    flowCode: 'event_demo',
    flowName: '事件流程',
    modelValue: 'MIMIC',
    formBinding: null,
    nodeList: [
      {
        nodeCode: 'start',
        nodeName: '开始',
        nodeType: 0,
        skipList: [{ nextNodeCode: 'apply', skipType: 'PASS' }],
      },
      {
        nodeCode: 'apply',
        nodeName: '发起人',
        nodeType: 1,
        permissionFlag: '${initiator}',
        skipList: [{ nextNodeCode: 'review', skipType: 'PASS' }],
      },
      {
        attachedToNodeCode: 'review',
        eventName: 'leave.timeout',
        eventType: 'TIMER_BOUNDARY',
        interrupting: 'N',
        nodeCode: 'review',
        nodeName: '主管审批',
        nodeType: 1,
        permissionFlag: 'role:2',
        skipList: [{ nextNodeCode: 'end', skipType: 'PASS' }],
      },
      {
        nodeCode: 'end',
        nodeName: '结束',
        nodeType: 2,
        skipList: [],
      },
    ],
  };
}

describe('事件字段透传（W-04）', () => {
  it('parse 后节点应保留事件四字段', () => {
    const document = parseDefinition(definitionWithTimerBoundary());
    const review = document.steps[0];
    expect(review?.kind).toBe('approval');
    expect(review && 'event' in review ? review.event : undefined).toEqual({
      attachedToNodeCode: 'review',
      eventName: 'leave.timeout',
      eventType: 'TIMER_BOUNDARY',
      interrupting: 'N',
    });
  });

  it('serialize(parse(def)) 事件字段应原值往返', () => {
    const document = parseDefinition(definitionWithTimerBoundary());
    const next = serializeDocument(document);
    const review = next.nodeList.find((node) => node.nodeCode === 'review');
    expect(review?.eventType).toBe('TIMER_BOUNDARY');
    expect(review?.eventName).toBe('leave.timeout');
    expect(review?.attachedToNodeCode).toBe('review');
    expect(review?.interrupting).toBe('N');
  });

  it('保存兜底应把设计器丢弃的事件字段按 nodeCode 合并回来', () => {
    const original: DefJson = {
      formBinding: null,
      nodeList: [
        {
          attachedToNodeCode: 'review',
          eventName: 'leave.timeout',
          eventType: 'TIMER_BOUNDARY',
          interrupting: 'N',
          nodeCode: 'review',
          skipList: [],
        },
      ],
    };
    // 模拟设计器丢失四字段后的序列化结果
    const serialized: DefJson = {
      formBinding: null,
      nodeList: [{ nodeCode: 'review', skipList: [] }],
    };

    const merged = mergeNodeEvents(original, serialized);

    expect(merged.nodeList[0]).toMatchObject({
      attachedToNodeCode: 'review',
      eventName: 'leave.timeout',
      eventType: 'TIMER_BOUNDARY',
      interrupting: 'N',
    });
  });

  it('保存兜底不应覆盖设计器显式写入的值，也不应给新节点凭空补事件', () => {
    const original: DefJson = {
      formBinding: null,
      nodeList: [
        { eventType: 'TIMER_CATCH', nodeCode: 'review', skipList: [] },
        { eventType: 'MESSAGE_CATCH', nodeCode: 'removed', skipList: [] },
      ],
    };
    const serialized: DefJson = {
      formBinding: null,
      nodeList: [
        { eventType: 'MESSAGE_BOUNDARY', nodeCode: 'review', skipList: [] },
        { nodeCode: 'brand_new', skipList: [] },
      ],
    };

    const merged = mergeNodeEvents(original, serialized);

    expect(merged.nodeList[0]?.eventType).toBe('MESSAGE_BOUNDARY');
    expect(merged.nodeList[1]?.eventType).toBeUndefined();
  });

  it('pickNodeEvent 忽略空串与空白，只保留真实配置', () => {
    expect(pickNodeEvent({ eventType: ' ', eventName: ' x ' })).toEqual({
      eventName: 'x',
    });
    expect(pickNodeEvent(null)).toEqual({});
  });

  it('无事件配置的流程序列化后不应凭空产生事件字段', () => {
    const doc = createEmptyDocument();
    doc.flowCode = 'plain';
    doc.flowName = '普通流程';
    const next = serializeDocument(doc);
    for (const node of next.nodeList) {
      expect(node.eventType).toBeUndefined();
    }
  });
});
