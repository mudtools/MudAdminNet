import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { Alert, Button } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import SchedulerPage from '../index.vue';

const api = vi.hoisted(() => ({
  jobInstances: vi.fn(),
  jobOverview: vi.fn(),
}));

vi.mock('@/api/monitor/job', () => api);

// 页面骨架依赖的 Page 容器来自 @/components barrel，测试只关心调度页自身的编排
vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: { slots: Record<string, () => unknown> }) =>
      () =>
        h('main', null, slots.default?.() as never),
  },
}));

// 任务/日志/实例三个 Tab 依赖 vxe-table 与抽屉链，本用例只验证页顶告警与 Tab 联动
vi.mock('../components/job-table.vue', () => ({
  default: { name: 'JobTable', template: '<div data-test="jobs" />' },
}));

vi.mock('../components/job-log-panel.vue', () => ({
  default: { name: 'JobLogPanel', template: '<div data-test="logs" />' },
}));

vi.mock('../components/instance-table.vue', () => ({
  default: { name: 'InstanceTable', template: '<div data-test="instances" />' },
}));

/** 概览请求结果（真实概览面板上报 workerStatus，页顶告警据此渲染） */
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
  api.jobInstances.mockResolvedValue([]);
});

describe('调度中心页执行端告警编排', () => {
  it('概览上报 online 时不渲染页顶告警', async () => {
    const wrapper = mount(SchedulerPage);
    await flushPromises();

    expect(wrapper.findComponent(Alert).exists()).toBe(false);
  });

  it('概览上报 offline 时渲染页顶告警，并可由「查看实例」切到实例 Tab', async () => {
    api.jobOverview.mockResolvedValue({
      ...overviewBase,
      workerStatus: 'offline',
    });

    const wrapper = mount(SchedulerPage);
    await flushPromises();

    expect(wrapper.findComponent(Alert).props('type')).toBe('warning');
    expect(wrapper.find('[data-test="instances"]').exists()).toBe(false);

    const viewInstances = wrapper
      .findAllComponents(Button)
      .find((button) => button.text().replace(/\s+/g, '').includes('查看实例'));
    expect(viewInstances).toBeDefined();

    await viewInstances?.vm.$emit('click');
    await flushPromises();

    // 共享 activeTab：切 Tab 后实例面板挂载
    expect(wrapper.find('[data-test="instances"]').exists()).toBe(true);
  });
});
