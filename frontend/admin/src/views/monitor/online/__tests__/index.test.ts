import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h, KeepAlive, nextTick, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import OnlineIndex from '../index.vue';

const api = vi.hoisted(() => ({
  forceLogout: vi.fn(),
  onlineList: vi.fn(),
}));

const search = vi.hoisted(() => ({ keyword: '' }));

/** 记录测试期间表格代理的提交动作（query / reload） */
const proxyCalls = vi.hoisted(
  () => [] as { code: string; params: Record<string, any> }[],
);

/**
 * 页面测试用 VxeGrid 轻量桩：首挂执行一次代理查询，commitProxy 驱动刷新。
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
      const rows = ref<any[]>([]);
      const page = { currentPage: 1, pageSize: 10 };

      async function load(formValues?: unknown) {
        const ajax = config.proxyConfig?.ajax;
        if (!ajax?.query) {
          return;
        }
        const result = await ajax.query({ page }, formValues ?? {});
        rows.value = result?.rows ?? [];
      }

      function commitProxy(code: string, params: Record<string, any> = {}) {
        proxyCalls.push({ code, params });
        if (code === 'reload') {
          page.currentPage = 1;
        }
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

vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('main', slots.default?.()),
  },
}));

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async (_ref: unknown, rawFormValues?: unknown) => {
    if (
      rawFormValues &&
      typeof rawFormValues === 'object' &&
      !(rawFormValues instanceof Event)
    ) {
      return { ...(rawFormValues as Record<string, any>) };
    }
    return {};
  },
  useTableQuery: (searchFormRef: any, tableRef: any) => ({
    query: async () => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('query', formValues);
    },
    reload: async () => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('reload', formValues);
    },
  }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('../online-search.vue', () => ({
  default: {
    name: 'OnlineSearchForm',
    setup: (_: unknown, { expose }: any) => {
      expose({
        getValues: () => ({ keyword: search.keyword }),
        resetFields: () => {},
      });
      return () => h('div');
    },
  },
}));

const ActionButtonStub = defineComponent({
  name: 'ActionButton',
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

vi.mock('antdv-next', () => ({
  Button: {
    emits: ['click'],
    setup:
      (_: unknown, { emit, slots }: any) =>
      () =>
        h(
          'button',
          { class: 'refresh-btn', onClick: () => emit('click') },
          slots.default?.(),
        ),
  },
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
        h('span', slots.default?.()),
  },
  Tooltip: {
    props: ['title'],
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('span', slots.default?.()),
  },
}));

vi.mock('@antdv-next/icons', () => ({
  ReloadOutlined: {
    setup: () => () => h('i', { class: 'reload-icon' }),
  },
}));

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
  return mount(OnlineIndex, {
    global: {
      components: { ActionButton: ActionButtonStub },
    },
  });
}

function mountWithKeepAlive() {
  const show = ref(true);
  const wrapper = mount(
    defineComponent({
      setup: () => () =>
        h(KeepAlive, null, {
          default: () => (show.value ? h(OnlineIndex) : null),
        }),
    }),
    {
      global: {
        components: { ActionButton: ActionButtonStub },
      },
    },
  );
  return { wrapper, show };
}

async function toggleKeepAlive(show: ReturnType<typeof ref<boolean>>) {
  show.value = !show.value;
  await nextTick();
  await flushPromises();
}

beforeEach(() => {
  vi.clearAllMocks();
  proxyCalls.length = 0;
  search.keyword = '';
  api.onlineList.mockResolvedValue({ rows: [sessionA, sessionSelf], total: 2 });
  api.forceLogout.mockResolvedValue(undefined);
  vi.useFakeTimers({ shouldAdvanceTime: true });
});

afterEach(() => {
  vi.useRealTimers();
});

describe('在线用户监控页', () => {
  it('首屏经代理查询加载会话并按假分页切片', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.onlineList).toHaveBeenCalledTimes(1);
    const table = wrapper.findComponent(gridStubHolder.current);
    expect((table.vm as any).getData()).toHaveLength(2);
    expect(wrapper.html()).toContain('共 2 个在线会话');
    wrapper.unmount();
  });

  it('手动刷新把搜索表单关键词合并进查询参数', async () => {
    search.keyword = 'admin';
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.refresh-btn').trigger('click');
    await flushPromises();

    expect(api.onlineList).toHaveBeenLastCalledWith({ keyword: 'admin' });
    wrapper.unmount();
  });

  it('挂载后按 30s 自动刷新当前页', async () => {
    const wrapper = mountPage();
    await flushPromises();
    expect(api.onlineList).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(30_000);
    await flushPromises();
    expect(api.onlineList).toHaveBeenCalledTimes(2);

    wrapper.unmount();
  });

  it('轮询失败保留快照且计时器不停', async () => {
    const wrapper = mountPage();
    await flushPromises();
    expect(api.onlineList).toHaveBeenCalledTimes(1);

    api.onlineList.mockRejectedValueOnce(new Error('network down'));
    vi.advanceTimersByTime(30_000);
    await flushPromises();
    expect(api.onlineList).toHaveBeenCalledTimes(2);

    // 失败后仍保留上一次快照，且下一周期继续轮询
    const table = wrapper.findComponent(gridStubHolder.current);
    expect((table.vm as any).getData()).toHaveLength(2);
    vi.advanceTimersByTime(30_000);
    await flushPromises();
    expect(api.onlineList).toHaveBeenCalledTimes(3);

    wrapper.unmount();
  });

  it('卸载后停止自动刷新', async () => {
    const wrapper = mountPage();
    await flushPromises();

    wrapper.unmount();
    vi.advanceTimersByTime(120_000);
    await flushPromises();
    expect(api.onlineList).toHaveBeenCalledTimes(1);
  });

  it('强退调用账号级接口并回第一页刷新', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.confirm-btn').trigger('click');
    await flushPromises();

    expect(api.forceLogout).toHaveBeenCalledWith('token-a');
    expect(proxyCalls.some((call) => call.code === 'reload')).toBe(true);

    wrapper.unmount();
  });

  it('当前会话行禁用强退入口', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const disabledButtons = wrapper.findAll('.action-btn[disabled]');
    expect(disabledButtons).toHaveLength(1);
    // 当前会话行不渲染确认按钮，避免误触账号级撤销把自己踢下线
    expect(wrapper.findAll('.confirm-btn')).toHaveLength(1);

    wrapper.unmount();
  });

  it('KeepAlive 切走暂停轮询、切回立即刷新（首挂不重复请求）', async () => {
    const { wrapper, show } = mountWithKeepAlive();
    await flushPromises();
    // 首挂时 onMounted + onActivated 连续触发，只应产生一次首屏查询
    expect(api.onlineList).toHaveBeenCalledTimes(1);

    await toggleKeepAlive(show);
    vi.advanceTimersByTime(120_000);
    await flushPromises();
    expect(api.onlineList).toHaveBeenCalledTimes(1);

    await toggleKeepAlive(show);
    expect(api.onlineList).toHaveBeenCalledTimes(2);

    wrapper.unmount();
  });
});
