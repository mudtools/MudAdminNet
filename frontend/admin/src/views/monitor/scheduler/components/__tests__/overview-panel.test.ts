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
  onlineInstances: 0,
  successRate: 0,
  upcoming: [],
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
  });

  it('切换统计窗口后按新窗口重新查询', async () => {
    const wrapper = shallowMount(OverviewPanel);
    await flushPromises();

    await wrapper.findComponent(Segmented).vm.$emit('update:value', 1);
    await flushPromises();

    expect(api.jobOverview).toHaveBeenLastCalledWith(1);
  });
});
