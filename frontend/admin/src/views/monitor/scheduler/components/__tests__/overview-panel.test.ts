import { config, flushPromises, shallowMount } from '@vue/test-utils';

import { Alert, Card, Empty, Segmented } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import OverviewPanel from '../overview-panel.vue';

const api = vi.hoisted(() => ({ jobOverview: vi.fn() }));

vi.mock('@/api/monitor/job', () => ({ jobOverview: api.jobOverview }));

// shallowMount 默认不渲染子组件插槽，需展开 Card 才能检查空态
config.global.renderStubDefaultSlot = true;

const emptyOverview = {
  averageCostMs: 0,
  executions: 0,
  failed: 0,
  failureTop: [],
  instanceRegistry: 'Single',
  onlineInstances: 0,
  successRate: 0,
  upcoming: [],
  useAdoStore: false,
  workerOnlineCount: 0,
  workerStatus: 'undetectable',
};

beforeEach(() => {
  vi.clearAllMocks();
  api.jobOverview.mockResolvedValue(emptyOverview);
});

describe('调度运行概览', () => {
  it('窗口内无执行记录时仍渲染失败/即将触发区与空态提示', async () => {
    const wrapper = shallowMount(OverviewPanel);
    await flushPromises();

    expect(api.jobOverview).toHaveBeenCalledWith(24);
    expect(wrapper.text()).toContain('窗口内尚无执行记录');
    // 执行端运行态透传给页顶告警（PRD-13 F2）
    expect(wrapper.emitted('workerStatus')).toEqual([['undetectable']]);

    const titles = wrapper
      .findAllComponents(Card)
      .map((card) => card.props('title'));
    expect(titles).toContain('失败 Top5');
    expect(titles).toContain('即将触发 Top5');

    expect(
      wrapper
        .findAllComponents(Empty)
        .map((empty) => empty.props('description')),
    ).toEqual(['窗口内无失败记录', '暂无已调度的触发器']);
  });

  it('加载失败时展示错误提示且不渲染空态区块', async () => {
    api.jobOverview.mockRejectedValueOnce(new Error('网关超时'));

    const wrapper = shallowMount(OverviewPanel);
    await flushPromises();

    expect(wrapper.findComponent(Alert).props('message')).toBe(
      '概览加载失败，请稍后重试',
    );
    expect(wrapper.html()).not.toContain('窗口内尚无执行记录');
    expect(wrapper.findAllComponents(Empty)).toHaveLength(0);
    // 加载失败不透传状态，避免页顶告警基于脏数据误报
    expect(wrapper.emitted('workerStatus')).toBeUndefined();
  });

  it('切换统计窗口后按新窗口重新查询', async () => {
    const wrapper = shallowMount(OverviewPanel);
    await flushPromises();

    await wrapper.findComponent(Segmented).vm.$emit('update:value', 1);
    await flushPromises();

    expect(api.jobOverview).toHaveBeenLastCalledWith(1);
  });

  it('指标主值为在线执行端并附全角色实例数副信息', async () => {
    api.jobOverview.mockResolvedValue({
      ...emptyOverview,
      instanceRegistry: 'Redis',
      onlineInstances: 3,
      workerOnlineCount: 2,
      workerStatus: 'online',
    });

    const wrapper = shallowMount(OverviewPanel);
    await flushPromises();

    expect(wrapper.text()).toContain('在线执行端');
    expect(wrapper.text()).toContain('含管理端共 3 个实例');
    expect(wrapper.emitted('workerStatus')).toEqual([['online']]);
  });

  it('可检测模式下执行端全停时指标标红', async () => {
    api.jobOverview.mockResolvedValue({
      ...emptyOverview,
      executions: 2,
      instanceRegistry: 'Redis',
      onlineInstances: 1,
      successRate: 100,
      workerOnlineCount: 0,
      workerStatus: 'offline',
    });

    const wrapper = shallowMount(OverviewPanel);
    await flushPromises();

    expect(wrapper.html()).toContain('text-red-500');
  });

  it('单机注册表（undetectable）不做红色告警避免假红', async () => {
    api.jobOverview.mockResolvedValue({
      ...emptyOverview,
      executions: 2,
      onlineInstances: 0,
      successRate: 100,
      workerOnlineCount: 0,
      workerStatus: 'undetectable',
    });

    const wrapper = shallowMount(OverviewPanel);
    await flushPromises();

    expect(wrapper.html()).not.toContain('text-red-500');
  });
});
