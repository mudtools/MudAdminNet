import { config, flushPromises, mount, shallowMount } from '@vue/test-utils';
import { defineComponent, h, KeepAlive, nextTick, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import InstanceTable from '../instance-table.vue';

const api = vi.hoisted(() => ({ jobInstances: vi.fn() }));

vi.mock('@/api/monitor/job', () => ({ jobInstances: api.jobInstances }));
// 测试环境不引入 vxe-table 全量库与 vben grid 初始化链（preferenceManager 运行时依赖）：
// VxeGrid 桩需带 loadData 方法，组件 load() 会 await tableRef.loadData(rows)
vi.mock('vxe-table', () => ({
  VxeGrid: {
    methods: {
      loadData() {},
    },
    name: 'VxeGrid',
    props: ['options'],
    template: '<div />',
  },
}));
vi.mock('@/components/vxe-table', () => ({
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

const VxeGridStub = {
  methods: {
    loadData() {},
  },
  name: 'VxeGrid',
  setup(_: unknown, { slots }: any) {
    return () =>
      h('div', [slots['toolbar-left']?.(), slots['toolbar-right']?.()]);
  },
};

config.global.renderStubDefaultSlot = true;

const workerInstance = {
  current: false,
  instanceId: 'w-1',
  lastHeartbeatAt: null,
  online: true,
  role: 'worker',
};

beforeEach(() => {
  vi.clearAllMocks();
  api.jobInstances.mockResolvedValue([workerInstance]);
  // shouldAdvanceTime：让 VTU flushPromises 的 setTimeout(0) 在假时钟下仍能推进
  vi.useFakeTimers({ shouldAdvanceTime: true });
});

afterEach(() => {
  vi.useRealTimers();
});

describe('调度实例自动刷新', () => {
  it('挂载后加载实例并按 30s 自动刷新', async () => {
    const wrapper = shallowMount(InstanceTable, {
      global: { stubs: { VxeGrid: VxeGridStub } },
    });
    await flushPromises();
    expect(api.jobInstances).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(30_000);
    expect(api.jobInstances).toHaveBeenCalledTimes(2);

    wrapper.unmount();
  });

  it('卸载后停止自动刷新', async () => {
    const wrapper = shallowMount(InstanceTable, {
      global: { stubs: { VxeGrid: VxeGridStub } },
    });
    await flushPromises();

    vi.advanceTimersByTime(30_000);
    expect(api.jobInstances).toHaveBeenCalledTimes(2);

    wrapper.unmount();
    vi.advanceTimersByTime(120_000);
    expect(api.jobInstances).toHaveBeenCalledTimes(2);
  });

  it('首屏加载失败仍启动计时器，后续轮询保留上一次快照', async () => {
    api.jobInstances.mockRejectedValueOnce(new Error('registry unavailable'));

    const wrapper = shallowMount(InstanceTable, {
      global: { stubs: { VxeGrid: VxeGridStub } },
    });
    await flushPromises();
    expect(api.jobInstances).toHaveBeenCalledTimes(1);

    // 首屏失败不得中断盯守：计时器仍要建立，30s 后继续轮询
    vi.advanceTimersByTime(30_000);
    expect(api.jobInstances).toHaveBeenCalledTimes(2);

    wrapper.unmount();
  });

  it('手动刷新拉取最新状态并重置计时起点', async () => {
    const wrapper = shallowMount(InstanceTable, {
      global: { stubs: { VxeGrid: VxeGridStub } },
    });
    await flushPromises();
    expect(api.jobInstances).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(15_000);
    await (wrapper.vm as unknown as { refresh: () => Promise<void> }).refresh();
    expect(api.jobInstances).toHaveBeenCalledTimes(2);

    // 重置后未到 30s 不再触发
    vi.advanceTimersByTime(29_999);
    expect(api.jobInstances).toHaveBeenCalledTimes(2);

    vi.advanceTimersByTime(1);
    expect(api.jobInstances).toHaveBeenCalledTimes(3);

    wrapper.unmount();
  });

  it('展示最后更新时间，加载失败时保留上次时间', async () => {
    const wrapper = shallowMount(InstanceTable, {
      global: { stubs: { VxeGrid: VxeGridStub } },
    });
    await flushPromises();

    expect(wrapper.text()).toContain('最后更新：');

    api.jobInstances.mockRejectedValueOnce(new Error('network down'));
    await (wrapper.vm as unknown as { refresh: () => Promise<void> }).refresh();
    expect(wrapper.text()).toContain('最后更新：');

    wrapper.unmount();
  });

  it('KeepAlive 切走暂停轮询、切回立即刷新（首挂不重复请求）', async () => {
    const show = ref(true);
    const wrapper = mount(
      defineComponent({
        setup: () => () =>
          h(KeepAlive, null, {
            default: () => (show.value ? h(InstanceTable) : null),
          }),
      }),
      { global: { stubs: { VxeGrid: VxeGridStub } } },
    );
    await flushPromises();
    expect(api.jobInstances).toHaveBeenCalledTimes(1);

    show.value = false;
    await nextTick();
    await flushPromises();
    vi.advanceTimersByTime(120_000);
    await flushPromises();
    expect(api.jobInstances).toHaveBeenCalledTimes(1);

    show.value = true;
    await nextTick();
    await flushPromises();
    expect(api.jobInstances).toHaveBeenCalledTimes(2);

    vi.advanceTimersByTime(30_000);
    await flushPromises();
    expect(api.jobInstances).toHaveBeenCalledTimes(3);

    wrapper.unmount();
  });
});
