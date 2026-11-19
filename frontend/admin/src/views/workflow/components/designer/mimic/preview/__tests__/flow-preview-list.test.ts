import type { PreviewRuntime } from '../../composables/use-preview-model';
import type { FlowDocument } from '../../model/types';

import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import { createEmptyDocument } from '../../model/types';
import FlowPreviewList from '../FlowPreviewList.vue';

function createDocument(): FlowDocument {
  return {
    ...createEmptyDocument(),
    flowName: '请假审批',
    flowCode: 'leave',
    steps: [
      {
        kind: 'approval',
        id: 'a',
        name: '经理审批',
        permissionFlag: ['role:1'],
        collaborativeWay: 'or',
        formCustom: 'N',
      },
      {
        kind: 'branch',
        id: 'gw',
        gateway: 'serial',
        branches: [
          {
            id: 'b1',
            name: '大额',
            condition: 'gt@@amount|1000',
            steps: [
              {
                kind: 'approval',
                id: 'b',
                name: '财务审批',
                permissionFlag: ['role:2'],
                collaborativeWay: 'or',
                formCustom: 'N',
              },
            ],
          },
          {
            id: 'b2',
            name: '其他情况',
            condition: '',
            steps: [],
          },
        ],
      },
    ],
  };
}

function createRuntime(): PreviewRuntime {
  return {
    nodes: new Map([
      [
        'a',
        {
          history: [
            {
              approveName: '李四',
              approverName: '李四',
              createTime: '2026-11-19 10:00:00',
              id: '1',
              message: '同意',
            } as any,
          ],
          status: 2,
        },
      ],
      ['b', { history: [], status: 1 }],
    ]),
  };
}

describe('FlowPreviewList', () => {
  it('渲染运行态状态、进度与办理记录', () => {
    const wrapper = mount(FlowPreviewList, {
      props: { document: createDocument(), runtime: createRuntime() },
    });
    const text = wrapper.text();
    expect(text).toContain('请假审批');
    expect(text).toContain('1/2 已完成');
    expect(text).toContain('已完成');
    expect(text).toContain('审批中');
    expect(text).toContain('李四');
    expect(text).toContain('同意');
    expect(text).toContain('已执行');
    wrapper.unmount();
  });

  it('设计态显示条件与审批人摘要', () => {
    const wrapper = mount(FlowPreviewList, {
      props: { document: createDocument() },
    });
    const text = wrapper.text();
    expect(text).toContain('条件分支');
    expect(text).toContain('amount > 1000');
    expect(text).toContain('其他情况');
    expect(text).toContain('角色(2)');
    wrapper.unmount();
  });
});
