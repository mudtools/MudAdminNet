import type { PreviewRuntime } from '../../composables/use-preview-model';
import type { FlowDocument } from '../../model/types';

import { flushPromises, mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import { createEmptyDocument } from '../../model/types';
import FlowPreviewList from '../FlowPreviewList.vue';

const { handlerFeedback } = vi.hoisted(() => ({
  handlerFeedback: vi.fn(async (flags: string[]) =>
    flags.includes('role:1')
      ? [{ storageId: 'role:1', handlerName: '部门负责人' }]
      : [],
  ),
}));

vi.mock('@/api/workflow/designer', () => ({ handlerFeedback }));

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
    expect(text).toContain('执行节点 1/2 已完成');
    expect(text).toContain('已完成');
    expect(text).toContain('审批中');
    expect(text).toContain('李四');
    expect(text).toContain('同意');
    expect(text).toContain('已执行');
    wrapper.unmount();
  });

  it('设计态显示条件与审批人摘要', async () => {
    const wrapper = mount(FlowPreviewList, {
      props: { document: createDocument() },
    });
    await flushPromises();
    const text = wrapper.text();
    expect(text).toContain('条件分支');
    expect(text).toContain('amount > 1000');
    expect(text).toContain('其他情况');
    // 已回显名称的办理人展示名称，未回显的保留可读兜底
    expect(text).toContain('部门负责人');
    expect(text).toContain('角色(2)');
    wrapper.unmount();
  });

  it('宽屏顶层分支渲染横向泳道', async () => {
    vi.stubGlobal(
      'matchMedia',
      vi.fn().mockImplementation((query: string) => ({
        matches: true,
        media: query,
        onchange: null,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
        addListener: vi.fn(),
        removeListener: vi.fn(),
        dispatchEvent: vi.fn(),
      })),
    );
    const wrapper = mount(FlowPreviewList, {
      props: { document: createDocument() },
    });
    await flushPromises();

    expect(wrapper.find('[data-preview-lane-layout="true"]').exists()).toBe(
      true,
    );
    expect(wrapper.findAll('.branch-lane').length).toBe(2);

    wrapper.unmount();
    vi.unstubAllGlobals();
  });
});
