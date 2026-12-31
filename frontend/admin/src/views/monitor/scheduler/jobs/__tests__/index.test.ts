import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SchedulerJobsPage from '../index.vue';

const nav = vi.hoisted(() => ({
  router: { push: vi.fn() },
}));

vi.mock('vue-router', () => ({ useRouter: () => nav.router }));

vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: { slots: Record<string, () => unknown> }) =>
      () =>
        h('main', null, slots.default?.() as never),
  },
}));

vi.mock('../../components/job-table.vue', () => ({
  default: {
    emits: ['filterJob'],
    name: 'JobTable',
    setup: () => () => h('div', { 'data-test': 'jobs' }),
  },
}));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('调度任务页', () => {
  it('查看任务执行历史时跳转执行历史页并携带任务名与分组', async () => {
    const wrapper = mount(SchedulerJobsPage);
    await flushPromises();

    wrapper
      .findComponent({ name: 'JobTable' })
      .vm.$emit('filterJob', { jobGroup: 'SYSTEM', jobName: '每日清理' });

    expect(nav.router.push).toHaveBeenCalledWith({
      path: '/scheduler/logs',
      query: { jobGroup: 'SYSTEM', jobName: '每日清理' },
    });
  });

  it('缺少分组时仅携带任务名，不写入空 query', async () => {
    const wrapper = mount(SchedulerJobsPage);
    await flushPromises();

    wrapper
      .findComponent({ name: 'JobTable' })
      .vm.$emit('filterJob', { jobName: '每日清理' });

    expect(nav.router.push).toHaveBeenCalledWith({
      path: '/scheduler/logs',
      query: { jobName: '每日清理' },
    });
  });
});
