import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AgentRunIndex from '../index.vue';

const testState = vi.hoisted(() => ({
  route: {
    path: '/ai-ops/agent-run',
    query: {} as Record<string, string | undefined>,
  },
  router: {
    push: vi.fn(),
    replace: vi.fn(),
  },
}));

vi.mock('vue-router', () => ({
  useRoute: () => testState.route,
  useRouter: () => testState.router,
}));

vi.mock('@/components', async () => {
  const { h } = await import('vue');
  return {
    Page: {
      name: 'PageStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', null, slots.default?.()),
    },
  };
});

vi.mock('../agent-run-records.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      emits: ['changeFilter', 'clearFilter'],
      name: 'AgentRunRecordsStub',
      props: ['jobId', 'jobName'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          h(
            'div',
            {
              class: 'records-stub',
              'data-job': props.jobId ?? '',
              'data-job-name': props.jobName ?? '',
            },
            [
              h('button', {
                class: 'clear-filter',
                onClick: () => emit('clearFilter'),
              }),
              h('button', {
                class: 'change-filter',
                onClick: () => emit('changeFilter', '5002'),
              }),
            ],
          ),
    },
  };
});

beforeEach(() => {
  testState.route = { path: '/ai-ops/agent-run', query: {} };
  vi.clearAllMocks();
});

describe('AI 运行记录页', () => {
  it('直接从路由 query 读取任务预筛', () => {
    testState.route = {
      path: '/ai-ops/agent-run',
      query: { jobId: '5001', jobName: '每日告警日报' },
    };
    const wrapper = mount(AgentRunIndex);
    const records = wrapper.findComponent({ name: 'AgentRunRecordsStub' });

    expect(records.props('jobId')).toBe('5001');
    expect(records.props('jobName')).toBe('每日告警日报');
  });

  it('清除任务预筛时仅移除任务相关 query', async () => {
    testState.route = {
      path: '/ai-ops/agent-run',
      query: { id: '7001', jobId: '5001', jobName: '每日告警日报' },
    };
    const wrapper = mount(AgentRunIndex);

    await wrapper.find('.clear-filter').trigger('click');

    expect(testState.router.replace).toHaveBeenCalledWith({
      path: '/ai-ops/agent-run',
      query: { id: '7001' },
    });
  });

  it('手动改填任务 ID 时更新 query 并移除旧任务名', async () => {
    testState.route = {
      path: '/ai-ops/agent-run',
      query: { jobId: '5001', jobName: '每日告警日报' },
    };
    const wrapper = mount(AgentRunIndex);

    await wrapper.find('.change-filter').trigger('click');

    expect(testState.router.replace).toHaveBeenCalledWith({
      path: '/ai-ops/agent-run',
      query: expect.objectContaining({ jobId: '5002' }),
    });
    const query = testState.router.replace.mock.calls[0]?.[0]?.query;
    expect(query.jobName).toBeUndefined();
  });
});
