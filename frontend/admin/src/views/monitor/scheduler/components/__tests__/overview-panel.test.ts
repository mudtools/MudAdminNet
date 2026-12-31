/* eslint-disable vue/require-prop-types -- 测试替身仅声明 prop 名，运行时无需类型推导。 */
import { config, flushPromises, shallowMount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { StatCard } from '@mud/ui/business';
import { Alert, Card, Empty, Segmented } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import OverviewPanel from '../overview-panel.vue';

const api = vi.hoisted(() => ({ jobOverview: vi.fn() }));

vi.mock('@/api/monitor/job', () => ({ jobOverview: api.jobOverview }));

// StatCard 替身：避免 shallowMount 自动 stub 把 prefix 等 prop patch 到 DOM 元素导致警告
const StatCardStub = defineComponent({
  props: ['color', 'desc', 'icon', 'suffix', 'title', 'value'],
  setup(props) {
    return () =>
      h('section', { 'data-stat-title': props.title }, [
        h('span', { 'data-stat-value': true }, String(props.value)),
        h('span', { 'data-stat-desc': true }, String(props.desc)),
      ]);
  },
});

// shallowMount 默认不渲染子组件插槽，需展开 Card 才能检查空态
config.global.renderStubDefaultSlot = true;

function mountPanel() {
  return shallowMount(OverviewPanel, {
    global: {
      stubs: { StatCard: StatCardStub },
    },
  });
}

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
    const wrapper = mountPanel();
    await flushPromises();

    expect(api.jobOverview).toHaveBeenCalledWith(24);
    expect(wrapper.text()).toContain('窗口内尚无执行记录');
    // 执行端运行态透传给页顶告警
    expect(wrapper.emitted('workerStatus')).toEqual([['undetectable']]);

    const cards = wrapper.findAllComponents(Card);
    expect(cards).toHaveLength(2);
    // 两张卡片均配置了带图标的自定义标题
    expect(
      cards.every((card) => typeof card.vm.$slots.title === 'function'),
    ).toBe(true);

    expect(
      wrapper
        .findAllComponents(Empty)
        .map((empty) => empty.props('description')),
    ).toEqual(['窗口内无失败记录', '暂无已调度的触发器']);
  });

  it('加载失败时展示错误提示且不渲染空态区块', async () => {
    api.jobOverview.mockRejectedValueOnce(new Error('网关超时'));

    const wrapper = mountPanel();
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
    const wrapper = mountPanel();
    await flushPromises();

    await wrapper.findComponent(Segmented).vm.$emit('update:value', 1);
    await flushPromises();

    expect(api.jobOverview).toHaveBeenLastCalledWith(1);
  });

  it('指标主值为在线执行端并附全角色实例数描述', async () => {
    api.jobOverview.mockResolvedValue({
      ...emptyOverview,
      instanceRegistry: 'Redis',
      onlineInstances: 3,
      workerOnlineCount: 2,
      workerStatus: 'online',
    });

    const wrapper = mountPanel();
    await flushPromises();

    expect(wrapper.emitted('workerStatus')).toEqual([['online']]);

    const stats = wrapper.findAllComponents(StatCard);
    expect(stats).toHaveLength(5);
    // 5 张指标卡均带图标与语义色
    for (const stat of stats) {
      expect(stat.props('icon')).toMatch(/^icon-\[lucide--/);
      expect(stat.props('color')).not.toBe('');
    }

    const workerStat = stats.at(-1);
    expect(workerStat?.props('title')).toBe('在线执行端');
    expect(workerStat?.props('desc')).toBe('含管理端共 3 个实例');
    expect(workerStat?.props('color')).toBe('success');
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

    const wrapper = mountPanel();
    await flushPromises();

    const workerStat = wrapper.findAllComponents(StatCard).at(-1);
    expect(workerStat?.props('color')).toBe('destructive');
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

    const wrapper = mountPanel();
    await flushPromises();

    const workerStat = wrapper.findAllComponents(StatCard).at(-1);
    expect(workerStat?.props('color')).not.toBe('destructive');
  });

  it('点击失败 Top5 下钻时携带任务名与分组', async () => {
    api.jobOverview.mockResolvedValue({
      ...emptyOverview,
      executions: 2,
      failureTop: [
        {
          failures: 2,
          jobDisplayName: '每日清理',
          jobGroup: 'SYSTEM',
          jobName: 'clean-job',
          lastFailureAt: null,
        },
      ],
      failed: 2,
    });

    const wrapper = mountPanel();
    await flushPromises();

    await wrapper.find('li').trigger('click');

    expect(wrapper.emitted('filterJob')).toEqual([
      [{ jobGroup: 'SYSTEM', jobName: 'clean-job' }],
    ]);
  });
});
