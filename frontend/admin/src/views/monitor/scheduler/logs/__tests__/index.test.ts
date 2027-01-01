import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SchedulerLogsPage from '../index.vue';

const state = vi.hoisted(() => ({
  replace: vi.fn(),
  route: { path: '/scheduler/logs', query: {} as Record<string, string> },
}));

vi.mock('vue-router', () => ({
  useRoute: () => state.route,
  useRouter: () => ({ replace: state.replace }),
}));

vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: { slots: Record<string, () => unknown> }) =>
      () =>
        h('main', null, slots.default?.() as never),
  },
}));

vi.mock('../../components/job-log-panel.vue', () => ({
  default: {
    emits: ['changeFilter', 'clearFilter'],
    name: 'JobLogPanel',
    props: ['jobFilter'],
    setup: () => () => h('div', { 'data-test': 'logs' }),
  },
}));

beforeEach(() => {
  vi.clearAllMocks();
  state.route.query = {};
});

describe('调度执行历史页', () => {
  it('无路由预筛时渲染日志面板且不携带任务筛选', async () => {
    const wrapper = mount(SchedulerLogsPage);
    await flushPromises();

    expect(wrapper.find('[data-test="logs"]').exists()).toBe(true);
    const panel = wrapper.findComponent({ name: 'JobLogPanel' });
    expect(panel.props('jobFilter')).toBeUndefined();
  });

  it('路由 query 中的任务名与分组作为预筛传给日志面板', async () => {
    state.route.query = { jobGroup: 'SYSTEM', jobName: '每日清理' };
    const wrapper = mount(SchedulerLogsPage);
    await flushPromises();

    const panel = wrapper.findComponent({ name: 'JobLogPanel' });
    expect(panel.props('jobFilter')).toEqual({
      jobGroup: 'SYSTEM',
      jobName: '每日清理',
    });
  });

  it('面板改填或清除任务预筛时写回路由 query，不写入空值', async () => {
    const wrapper = mount(SchedulerLogsPage);
    await flushPromises();
    const panel = wrapper.findComponent({ name: 'JobLogPanel' });

    panel.vm.$emit('changeFilter', { jobGroup: 'SYSTEM', jobName: '每日清理' });
    expect(state.replace).toHaveBeenLastCalledWith({
      path: '/scheduler/logs',
      query: { jobGroup: 'SYSTEM', jobName: '每日清理' },
    });

    panel.vm.$emit('changeFilter', { jobName: '每日清理' });
    expect(state.replace).toHaveBeenLastCalledWith({
      path: '/scheduler/logs',
      query: { jobName: '每日清理' },
    });

    panel.vm.$emit('clearFilter');
    expect(state.replace).toHaveBeenLastCalledWith({
      path: '/scheduler/logs',
      query: {},
    });
  });
});
