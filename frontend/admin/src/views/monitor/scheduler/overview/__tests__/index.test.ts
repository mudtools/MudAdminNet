import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { Alert, Button } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import SchedulerOverviewPage from '../index.vue';

const api = vi.hoisted(() => ({
  jobOverview: vi.fn(),
}));

const nav = vi.hoisted(() => ({
  router: { push: vi.fn() },
}));

vi.mock('@/api/monitor/job', () => api);
vi.mock('vue-router', () => ({ useRouter: () => nav.router }));

// 页面骨架依赖的 Page 容器来自 @/components barrel，测试只关心调度概览页自身的编排
vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: { slots: Record<string, () => unknown> }) =>
      () =>
        h('main', null, slots.default?.() as never),
  },
}));

const overviewBase = {
  averageCostMs: 0,
  executions: 2,
  failed: 0,
  failureTop: [],
  instanceRegistry: 'Redis',
  onlineInstances: 1,
  success: 2,
  successRate: 100,
  upcoming: [],
  useAdoStore: true,
  workerOnlineCount: 0,
  workerStatus: 'online',
};

beforeEach(() => {
  vi.clearAllMocks();
  api.jobOverview.mockResolvedValue({ ...overviewBase });
});

describe('调度运行概览页', () => {
  it('概览上报 online 时不渲染页顶告警', async () => {
    const wrapper = mount(SchedulerOverviewPage);
    await flushPromises();

    expect(wrapper.findComponent(Alert).exists()).toBe(false);
  });

  it('执行端离线时渲染页顶告警，「查看实例」跳转独立实例页', async () => {
    api.jobOverview.mockResolvedValue({
      ...overviewBase,
      workerStatus: 'offline',
    });

    const wrapper = mount(SchedulerOverviewPage);
    await flushPromises();

    expect(wrapper.findComponent(Alert).props('type')).toBe('warning');

    const viewInstances = wrapper
      .findAllComponents(Button)
      .find((button) => button.text().replace(/\s+/g, '').includes('查看实例'));
    expect(viewInstances).toBeDefined();

    await viewInstances?.vm.$emit('click');
    expect(nav.router.push).toHaveBeenCalledWith('/scheduler/instances');
  });

  it('点击失败 Top5 跳转执行历史页并携带任务名与分组', async () => {
    api.jobOverview.mockResolvedValue({
      ...overviewBase,
      executions: 2,
      failed: 2,
      failureTop: [
        {
          failures: 2,
          jobDisplayName: '每日清理',
          jobGroup: 'SYSTEM',
          jobName: 'clean-job',
          lastFailureAt: null,
        },
      ],
    });

    const wrapper = mount(SchedulerOverviewPage);
    await flushPromises();

    await wrapper.find('li').trigger('click');

    expect(nav.router.push).toHaveBeenCalledWith({
      path: '/scheduler/logs',
      query: { jobGroup: 'SYSTEM', jobName: 'clean-job' },
    });
  });
});
