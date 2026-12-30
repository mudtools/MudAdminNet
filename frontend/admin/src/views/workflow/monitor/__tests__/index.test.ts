import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h, KeepAlive, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import WorkflowMonitor from '../index.vue';

const api = vi.hoisted(() => ({
  overview: vi.fn(),
}));

vi.mock('@/api/workflow/monitor', () => ({
  workflowMonitorOverview: api.overview,
}));

vi.mock('@/components', () => ({
  Page: defineComponent({
    name: 'PageStub',
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  }),
}));

vi.mock('@/utils/dict', () => ({
  getDictOptions: () => [],
}));

vi.mock('@mud/foundation', () => ({
  DictEnum: { WF_BUSINESS_STATUS: 'wf_business_status' },
}));

vi.mock('@mud/styles/theme', () => ({
  brandTokens: { primary: '#1677ff', statusPalette: [], success: '#52c41a' },
}));

vi.mock('@antdv-next/icons', () => ({
  ReloadOutlined: 'ReloadOutlined',
}));

vi.mock('@vueuse/core', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@vueuse/core')>();
  return {
    ...actual,
    useDocumentVisibility: () => ref('visible'),
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) =>
    defineComponent({
      name,
      props,
      setup(props: Record<string, unknown>, { attrs, slots }: any) {
        return () =>
          h('div', { ...attrs, 'data-stub': name }, [
            ...(props.message ? [String(props.message)] : []),
            ...(slots.default?.() ?? []),
          ]);
      },
    });
  return {
    Alert: passthrough('Alert', ['message', 'showIcon', 'type']),
    Button: passthrough('Button', ['icon']),
    Card: passthrough('Card', ['bodyStyle']),
    Segmented: passthrough('Segmented', ['options', 'value']),
    Spin: passthrough('Spin', ['delay', 'size', 'spinning']),
  };
});

vi.mock('../components/base-chart.vue', () => ({
  default: defineComponent({
    name: 'BaseChart',
    props: ['height', 'option'],
    setup: () => () => h('div', { 'data-stub': 'BaseChart' }),
  }),
}));

function createOverview(overrides: Record<string, unknown> = {}) {
  return {
    activeInstances: 3,
    avgDurationMinutes: 12,
    autoPassRate: 0.5,
    dailyTrend: [],
    dueEventWaits: 1,
    finishedInstances: 9,
    generatedAt: '2026-01-01T00:00:00Z',
    pendingTasks: 4,
    statusDistribution: [],
    todayFinished: 2,
    todayStarted: 5,
    totalInstances: 12,
    ...overrides,
  };
}

describe('流程监控页', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.clearAllMocks();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('挂载后加载概览并按 30 秒自动刷新', async () => {
    api.overview.mockResolvedValue(createOverview());
    const wrapper = mount(WorkflowMonitor);
    await flushPromises();
    expect(api.overview).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('每 30 秒自动刷新');

    await vi.advanceTimersByTimeAsync(30_000);
    expect(api.overview).toHaveBeenCalledTimes(2);

    wrapper.unmount();
    await vi.advanceTimersByTimeAsync(60_000);
    expect(api.overview).toHaveBeenCalledTimes(2);
  });

  it('刷新失败时保留上一次快照并展示错误提示', async () => {
    api.overview.mockResolvedValueOnce(createOverview({ activeInstances: 42 }));
    const wrapper = mount(WorkflowMonitor);
    await flushPromises();
    expect(wrapper.text()).toContain('42');

    api.overview.mockRejectedValueOnce(new Error('网络异常'));
    await vi.advanceTimersByTimeAsync(30_000);
    await flushPromises();

    expect(wrapper.find('[data-stub="Alert"]').text()).toContain('网络异常');
    expect(wrapper.text()).toContain('42');
    wrapper.unmount();
  });

  it('手动刷新立即重新加载并重置自动刷新计时', async () => {
    api.overview.mockResolvedValue(createOverview());
    const wrapper = mount(WorkflowMonitor);
    await flushPromises();

    await vi.advanceTimersByTimeAsync(20_000);
    const button = wrapper
      .findAll('[data-stub="Button"]')
      .find((item) => item.text().includes('刷新'));
    expect(button?.exists()).toBe(true);
    await button?.trigger('click');
    await flushPromises();

    expect(api.overview).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(10_000);
    expect(api.overview).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(20_000);
    expect(api.overview).toHaveBeenCalledTimes(3);
    wrapper.unmount();
  });

  it('轮询失败后保留快照且下一轮仍继续轮询', async () => {
    api.overview.mockResolvedValueOnce(createOverview({ activeInstances: 7 }));
    const wrapper = mount(WorkflowMonitor);
    await flushPromises();

    api.overview.mockRejectedValueOnce(new Error('网络异常'));
    await vi.advanceTimersByTimeAsync(30_000);
    await flushPromises();
    expect(api.overview).toHaveBeenCalledTimes(2);
    expect(wrapper.text()).toContain('7');

    api.overview.mockResolvedValueOnce(createOverview({ activeInstances: 8 }));
    await vi.advanceTimersByTimeAsync(30_000);
    await flushPromises();
    expect(api.overview).toHaveBeenCalledTimes(3);
    expect(wrapper.text()).toContain('8');
    expect(wrapper.find('[data-stub="Alert"]').exists()).toBe(false);
    wrapper.unmount();
  });

  it('KeepAlive 切走暂停轮询，切回立即刷新并恢复轮询', async () => {
    api.overview.mockResolvedValue(createOverview());
    const show = ref(true);
    const Other = defineComponent({
      name: 'MonitorOther',
      setup: () => () => h('div', 'other'),
    });
    const Host = defineComponent({
      name: 'MonitorHost',
      setup: () => () =>
        h(KeepAlive, null, () => (show.value ? h(WorkflowMonitor) : h(Other))),
    });
    const wrapper = mount(Host);
    await flushPromises();
    expect(api.overview).toHaveBeenCalledTimes(1);

    show.value = false;
    await flushPromises();
    await vi.advanceTimersByTimeAsync(30_000);
    expect(api.overview).toHaveBeenCalledTimes(1);

    show.value = true;
    await flushPromises();
    expect(api.overview).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(30_000);
    expect(api.overview).toHaveBeenCalledTimes(3);
    wrapper.unmount();
  });
});
