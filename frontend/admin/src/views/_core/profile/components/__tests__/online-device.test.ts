import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import OnlineDevice from '../online-device.vue';

const api = vi.hoisted(() => ({
  forceLogout2: vi.fn(),
  onlineDeviceList: vi.fn(),
}));

/** 记录测试期间表格代理的提交动作（query / reload） */
const proxyCalls = vi.hoisted(
  () => [] as { code: string; params: Record<string, any> }[],
);

/** 最后一次挂载的 VxeGrid 配置（用于校验列裁剪与代理配置） */
const lastGridConfig = vi.hoisted(() => ({ current: null as any }));

/**
 * 组件测试用 VxeGrid 轻量桩：首挂执行一次代理查询，commitProxy 驱动刷新。
 * 定义在 vxe-table 的 mock 工厂内（异步 import vue），经 holder 暴露给用例。
 */
const gridStubHolder = vi.hoisted(() => ({ current: null as any }));

vi.mock('vxe-table', async () => {
  const { defineComponent, h, onMounted, ref } = await import('vue');

  const grid = defineComponent({
    name: 'VxeGrid',
    inheritAttrs: false,
    setup(_props, { attrs, expose, slots }) {
      const config = attrs as Record<string, any>;
      lastGridConfig.current = config;
      const rows = ref<any[]>([]);

      async function load(formValues?: unknown) {
        const ajax = config.proxyConfig?.ajax;
        if (!ajax?.query) {
          return;
        }
        const result = await ajax.query({ page: {} }, formValues ?? {});
        rows.value = result?.rows ?? [];
      }

      function commitProxy(code: string, params: Record<string, any> = {}) {
        proxyCalls.push({ code, params });
        return load(params);
      }

      expose({
        commitProxy,
        getData: () => rows.value,
      });

      onMounted(() => {
        void load();
      });

      function renderCell(column: any, row: any) {
        // 与真实 vxe 一致：列声明 slots.default 为插槽名，再到表格 slots 按名取值
        const slotName = column.slots?.default;
        const slot = typeof slotName === 'string' ? slots[slotName] : slotName;
        if (typeof slot === 'function') {
          return slot({ row });
        }
        return row[column.field] ?? '';
      }

      return () =>
        h('div', [
          h('div', { class: 'grid-toolbar' }, [
            slots['toolbar-left']?.(),
            slots['toolbar-right']?.(),
          ]),
          ...rows.value.map((row, index) =>
            h(
              'div',
              { class: 'row', 'data-row': index },
              (config.columns ?? [])
                .filter((column: any) => column.type !== 'seq')
                .map((column: any) => h('span', renderCell(column, row))),
            ),
          ),
        ]);
    },
  });
  gridStubHolder.current = grid;
  return { VxeGrid: grid };
});

vi.mock('@/api/monitor/online', () => api);

vi.mock('@/components/vxe-table', () => ({
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

// data.tsx 的真实列定义供两端共用，这里只屏蔽与在线设备无关的重型依赖
vi.mock('@mud/foundation', () => ({
  dateCell: () => 'FORMATTED',
}));

vi.mock('@/utils/render', () => ({
  renderBrowserIcon: () => null,
  renderOsIcon: () => null,
}));

vi.mock('antdv-next', () => ({
  Popconfirm: {
    props: ['disabled'],
    setup:
      (props: any, { emit, slots }: any) =>
      () =>
        h('div', [
          slots.default?.(),
          props.disabled
            ? null
            : h(
                'button',
                { class: 'confirm-btn', onClick: () => emit('confirm') },
                'confirm',
              ),
        ]),
  },
  Spin: {
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('div', slots.default?.()),
  },
  Tag: {
    props: ['color'],
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('span', { class: 'tag' }, slots.default?.()),
  },
  Tooltip: {
    props: ['title'],
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('span', slots.default?.()),
  },
}));

/** 模板里的 <a-button> 走全局注册，测试环境用等价的轻量按钮替代 */
const AButtonStub = defineComponent({
  name: 'AButton',
  props: ['danger', 'disabled'],
  setup:
    (props: any, { slots }: any) =>
    () =>
      h(
        'button',
        { class: 'action-btn', disabled: props.disabled },
        slots.default?.(),
      ),
});

const sessionA = {
  browser: 'Chrome',
  deptName: '总部',
  deviceId: 'dev-a',
  ipaddr: '127.0.0.1',
  isCurrent: false,
  loginLocation: '内网',
  loginTime: '1795325906138',
  os: 'Windows 10',
  tokenId: 'token-a',
  userName: 'admin',
};

const sessionSelf = {
  ...sessionA,
  deviceId: 'dev-self',
  isCurrent: true,
  tokenId: 'token-self',
};

function mountPage() {
  // VxeGrid 由上方 vi.mock('vxe-table') 提供，不能再经 stubs 覆盖（否则丢失 exposed）
  return mount(OnlineDevice, {
    global: {
      components: { AButton: AButtonStub },
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  proxyCalls.length = 0;
  api.onlineDeviceList.mockResolvedValue({
    rows: [sessionA, sessionSelf],
    total: 2,
  });
  api.forceLogout2.mockResolvedValue(undefined);
});

describe('个人中心在线设备', () => {
  it('首屏加载在线设备并渲染当前会话标识', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.onlineDeviceList).toHaveBeenCalledTimes(1);
    const table = wrapper.findComponent(gridStubHolder.current);
    expect((table.vm as any).getData()).toHaveLength(2);
    expect(wrapper.html()).toContain('我的在线设备');
    // 当前会话行渲染蓝色标签文案，非当前行渲染占位符
    expect(wrapper.findAll('.tag')).toHaveLength(1);
    wrapper.unmount();
  });

  it('裁剪个人中心不需要的账号与部门列', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const fields: string[] = (lastGridConfig.current?.columns ?? []).map(
      (column: any) => column.field,
    );
    expect(fields).not.toContain('userName');
    expect(fields).not.toContain('deptName');
    expect(fields).toContain('isCurrent');
    expect(fields).toContain('action');
    wrapper.unmount();
  });

  it('当前会话行禁用强退入口且不渲染确认按钮', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.findAll('.action-btn[disabled]')).toHaveLength(1);
    // 只有非当前会话行可以触发确认，避免误撤本机把自己踢下线
    expect(wrapper.findAll('.confirm-btn')).toHaveLength(1);
    wrapper.unmount();
  });

  it('确认强退调用个人中心接口并重新查询', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.confirm-btn').trigger('click');
    await flushPromises();

    expect(api.forceLogout2).toHaveBeenCalledWith('token-a');
    expect(proxyCalls.some((call) => call.code === 'query')).toBe(true);
    expect(api.onlineDeviceList).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });
});
