import { mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AgentRunIndex from '../index.vue';

const testState = vi.hoisted(() => ({
  route: { query: {} as Record<string, string | undefined> },
}));

vi.mock('vue-router', () => ({
  useRoute: () => testState.route,
}));

vi.mock('@/components', async () => {
  const { h } = await import('vue');
  return {
    Page: {
      name: 'PageStub',
      setup:
        (_: any, { slots }: any) =>
        () =>
          h('main', null, slots.default?.()),
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    TabPane: {
      name: 'TabPaneStub',
      setup:
        (_: any, { slots }: any) =>
        () =>
          h('div', { class: 'tab-pane' }, slots.default?.()),
    },
    Tabs: {
      name: 'TabsStub',
      props: ['activeKey', 'destroyOnHidden'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          h(
            'div',
            { class: 'tabs', 'data-active': props.activeKey },
            slots.default?.(),
          ),
    },
  };
});

vi.mock('../auto-task-tab.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      emits: ['viewRuns'],
      name: 'AutoTaskTabStub',
      setup:
        (_: any, { emit }: any) =>
        () =>
          h('div', {
            class: 'tasks-stub',
            onClick: () =>
              emit('viewRuns', { jobId: '5001', jobName: '每日告警日报' }),
          }),
    },
  };
});

vi.mock('../agent-run-records.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      emits: ['clearFilter'],
      name: 'AgentRunRecordsStub',
      props: ['jobId', 'jobName'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          h('div', {
            class: 'records-stub',
            'data-job': props.jobId ?? '',
            onClick: () => emit('clearFilter'),
          }),
    },
  };
});

beforeEach(() => {
  testState.route = { query: {} };
});

describe('AI 自动任务页面 Tabs 编排', () => {
  it('默认进入自动任务 Tab', () => {
    const wrapper = mount(AgentRunIndex);
    expect(wrapper.find('.tabs').attributes('data-active')).toBe('tasks');
  });

  it('路由带 ?tab=runs 或 ?id= 时初始落在运行记录 Tab', () => {
    testState.route = { query: { tab: 'runs' } };
    expect(mount(AgentRunIndex).find('.tabs').attributes('data-active')).toBe(
      'runs',
    );

    testState.route = { query: { id: '7001' } };
    expect(mount(AgentRunIndex).find('.tabs').attributes('data-active')).toBe(
      'runs',
    );
  });

  it('任务行查看运行记录切到运行记录 Tab 并携带 jobId，可清除预筛', async () => {
    const wrapper = mount(AgentRunIndex);
    const tasks = wrapper.findComponent({ name: 'AutoTaskTabStub' });
    const records = wrapper.findComponent({ name: 'AgentRunRecordsStub' });

    expect(records.props('jobId')).toBeUndefined();

    await tasks.trigger('click');
    await nextTick();

    expect(wrapper.find('.tabs').attributes('data-active')).toBe('runs');
    expect(records.props('jobId')).toBe('5001');
    expect(records.props('jobName')).toBe('每日告警日报');

    await records.trigger('click');
    await nextTick();

    expect(wrapper.find('.tabs').attributes('data-active')).toBe('runs');
    expect(records.props('jobId')).toBeUndefined();
  });
});
