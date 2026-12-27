import type { LoginLog } from '@/api/monitor/logininfo/model';

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h, nextTick } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import LoginInfoIndex from '../index.vue';

const api = vi.hoisted(() => ({
  loginInfoClean: vi.fn(),
  loginInfoExport: vi.fn(),
  loginInfoList: vi.fn(),
  loginInfoRemove: vi.fn(),
  userUnlock: vi.fn(),
}));

const search = vi.hoisted(() => ({ values: {} as Record<string, any> }));
const modalConfirm = vi.hoisted(() => vi.fn());
const deleteModal = vi.hoisted(() => vi.fn());
const gridState = vi.hoisted(() => ({ page: 1, rows: [] as LoginLog[] }));
const gridHolder = vi.hoisted(() => ({ current: null as any }));

vi.mock('@/api/monitor/logininfo', () => api);

vi.mock('@/utils/modal', () => ({ confirmDeleteModal: deleteModal }));

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    ExportButton: defineComponent({
      name: 'ExportButton',
      setup: () => () => null,
    }),
    Page: defineComponent({
      name: 'PageStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    }),
    useVbenModal: () => [
      defineComponent({ name: 'ModalStub', setup: () => () => null }),
      { open: vi.fn(), setData: vi.fn() },
    ],
  };
});

vi.mock('@/components/vxe-table', async () => ({
  addSortParams: (params: Record<string, any>, sorts?: any[]) => {
    if (sorts?.length) {
      params.orderByColumn = sorts.map((s) => s.field).join(',');
      params.isAsc = sorts.map((s) => s.order).join(',');
    }
  },
  resolveQueryFormValues: async (_ref: unknown, raw?: unknown) => {
    if (raw && typeof raw === 'object' && !(raw instanceof Event)) {
      return { ...(raw as Record<string, any>) };
    }
    return { ...search.values };
  },
  useTableQuery: (
    searchFormRef: any,
    tableRef: any,
    onCompleted?: () => void,
  ) => ({
    query: async (params: Record<string, any> = {}) => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('query', {
        ...formValues,
        ...params,
      });
      onCompleted?.();
    },
    refreshAfterRemove: async () => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('query', { ...formValues });
      onCompleted?.();
      const grid = tableRef.value;
      if (!grid) {
        return;
      }
      const currentPage = grid.getCurrentPage();
      const rows = grid.getTableData().fullData ?? [];
      if (currentPage > 1 && rows.length === 0) {
        await grid.setCurrentPage(currentPage - 1);
      }
    },
    reload: async (params: Record<string, any> = {}) => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('reload', {
        ...formValues,
        ...params,
      });
      onCompleted?.();
    },
    reset: vi.fn(),
  }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('vxe-table', async () => {
  const { defineComponent, h, onMounted, ref } = await import('vue');
  const grid = defineComponent({
    name: 'VxeGrid',
    inheritAttrs: false,
    emits: ['checkboxAll', 'checkboxChange', 'sortChange'],
    setup(_props, { attrs, emit, expose }) {
      const config = attrs as Record<string, any>;
      const rows = ref<any[]>([]);
      const currentRows = ref<any[]>([]);
      const reserveRows = ref<any[]>([]);
      const page = { currentPage: gridState.page, pageSize: 10 };

      async function load(formValues?: unknown) {
        const ajax = config.proxyConfig?.ajax;
        if (!ajax?.query) {
          return;
        }
        const result = await ajax.query({ page, sorts: [] }, formValues ?? {});
        rows.value = result?.rows ?? [];
      }

      function commitProxy(code: string, params: Record<string, any> = {}) {
        if (code === 'reload') {
          page.currentPage = 1;
        }
        return load(params);
      }

      const setCurrentPage = vi.fn(async (next: number) => {
        page.currentPage = next;
        await load({});
      });

      expose({
        clearCheckboxReserve: () => {
          reserveRows.value = [];
        },
        clearCheckboxRow: () => {
          currentRows.value = [];
        },
        commitProxy,
        emitCheckboxAll: (records: any[], reserve: any[] = []) => {
          currentRows.value = records;
          reserveRows.value = reserve;
          emit('checkboxAll', {});
        },
        emitCheckboxChange: (records: any[], reserve: any[] = []) => {
          currentRows.value = records;
          reserveRows.value = reserve;
          emit('checkboxChange', {});
        },
        getCheckboxRecords: () => currentRows.value,
        getCheckboxReserveRecords: () => reserveRows.value,
        getCurrentPage: () => page.currentPage,
        getTableData: () => ({ fullData: rows.value }),
        setCurrentPage,
      });

      onMounted(() => {
        void load();
      });

      return () => h('div', { class: 'vxe-grid' });
    },
  });
  gridHolder.current = grid;
  return { VxeGrid: grid };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Button: defineComponent({
      name: 'AntButton',
      inheritAttrs: false,
      props: ['danger', 'disabled', 'icon', 'loading', 'type'],
      emits: ['click'],
      setup(props: any, { attrs, emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              ...attrs,
              'data-loading': String(Boolean(props.loading)),
              disabled: Boolean(props.disabled),
              onClick: (event: any) => {
                if (!props.disabled) {
                  emit('click', event);
                }
              },
            },
            slots.default?.(),
          );
      },
    }),
    Popconfirm: defineComponent({
      name: 'PopconfirmStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    }),
    Space: defineComponent({
      name: 'SpaceStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    }),
    Spin: defineComponent({
      name: 'SpinStub',
      props: ['spinning'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    }),
    Tooltip: defineComponent({
      name: 'TooltipStub',
      props: ['title'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          h('span', { 'data-tooltip': props.title }, slots.default?.()),
    }),
  };
});

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return {
    ClearOutlined: icon,
    DeleteOutlined: icon,
    UnlockOutlined: icon,
  };
});

vi.mock('../logininfo-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'LogininfoSearchForm',
      emits: ['reset', 'submit'],
      setup(_: unknown, { expose, slots }: any) {
        expose({
          getValues: () => search.values,
          resetFields: () => {
            search.values = {};
          },
        });
        return () => h('div', { class: 'search-form' }, slots.toolbar?.());
      },
    }),
  };
});

vi.mock('../login-info-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'LoginInfoModalStub',
      setup: () => () => null,
    }),
  };
});

function row(infoId: string, status: string, userName: string): LoginLog {
  return {
    browser: 'Chrome',
    clientKey: 'mud-admin-2026',
    deviceType: 'pc',
    infoId,
    ipaddr: '127.0.0.1',
    loginLocation: '内网IP',
    loginTime: '2026-01-01T00:00:00Z',
    msg: status === '1' ? '密码错误' : '登录成功',
    os: 'Windows',
    status,
    userName,
  };
}

function failedRow(infoId = '1', userName = 'bob') {
  return row(infoId, '1', userName);
}

function firstCallArg(mock: any) {
  const call = mock.mock.calls[0];
  if (!call) {
    throw new Error('mock 未被调用');
  }
  return call[0];
}

function findButton(wrapper: ReturnType<typeof mount>, text: string) {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text().trim() === text);
  if (!button) {
    throw new Error(`未找到按钮：${text}`);
  }
  return button;
}

function mountPage() {
  return mount(LoginInfoIndex, {
    global: {
      components: {
        'action-button': defineComponent({
          name: 'ActionButtonStub',
          props: ['danger', 'disabled', 'loading'],
          setup:
            (_: any, { slots }: any) =>
            () =>
              h('button', slots.default?.()),
        }),
      },
      directives: { access: {} },
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  search.values = {};
  gridState.page = 1;
  gridState.rows = [failedRow(), row('2', '0', 'alice')];
  api.loginInfoList.mockImplementation(async () => ({
    rows: gridState.rows,
    total: gridState.rows.length,
  }));
  api.userUnlock.mockResolvedValue(undefined);
  api.loginInfoRemove.mockResolvedValue(undefined);
  api.loginInfoClean.mockResolvedValue(undefined);
  deleteModal.mockImplementation(() => undefined);
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: modalConfirm },
  });
});

describe('登录日志页面交互', () => {
  it('单选失败行解锁可用，确认后调用接口并清空选中', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);

    expect(findButton(wrapper, '解锁').attributes('disabled')).toBeDefined();

    (grid.vm as any).emitCheckboxChange([failedRow()]);
    await nextTick();
    expect(findButton(wrapper, '解锁').attributes('disabled')).toBeUndefined();

    await findButton(wrapper, '解锁').trigger('click');
    expect(modalConfirm).toHaveBeenCalledTimes(1);
    const confirmConfig = firstCallArg(modalConfirm) as any;
    expect(confirmConfig.content).toContain('bob');

    await confirmConfig.onOk();
    await flushPromises();

    expect(api.userUnlock).toHaveBeenCalledWith('bob');
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect((grid.vm as any).getCheckboxReserveRecords()).toEqual([]);
    expect(findButton(wrapper, '解锁').attributes('disabled')).toBeDefined();
  });

  it('全选与跨页重复记录去重后按钮状态一致', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);
    const failed = failedRow();

    (grid.vm as any).emitCheckboxAll([failed], [failed]);
    await nextTick();
    expect(findButton(wrapper, '解锁').attributes('disabled')).toBeUndefined();

    (grid.vm as any).emitCheckboxChange([failed], [failedRow('3')]);
    await nextTick();
    expect(findButton(wrapper, '解锁').attributes('disabled')).toBeDefined();
    expect(findButton(wrapper, '删除').attributes('disabled')).toBeUndefined();
  });

  it('搜索提交与重置清空隐藏选中', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);
    const searchForm = wrapper.findComponent({ name: 'LogininfoSearchForm' });

    (grid.vm as any).emitCheckboxChange([failedRow()], [failedRow()]);
    await nextTick();
    searchForm.vm.$emit('submit', { status: '1' });
    await flushPromises();
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect((grid.vm as any).getCheckboxReserveRecords()).toEqual([]);
    expect(findButton(wrapper, '解锁').attributes('disabled')).toBeDefined();

    (grid.vm as any).emitCheckboxChange([failedRow()]);
    await nextTick();
    searchForm.vm.$emit('reset');
    await flushPromises();
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect(findButton(wrapper, '解锁').attributes('disabled')).toBeDefined();
  });

  it('批量删除后清空选中并在空页回退上一页', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);

    gridState.rows = [failedRow()];
    await (grid.vm as any).setCurrentPage(2);
    (grid.vm as any).emitCheckboxChange([failedRow()]);
    await nextTick();
    api.loginInfoRemove.mockImplementationOnce(async () => {
      gridState.rows = [];
    });

    await findButton(wrapper, '删除').trigger('click');
    const confirmConfig = firstCallArg(modalConfirm) as any;
    await confirmConfig.onOk();
    await flushPromises();

    expect(api.loginInfoRemove).toHaveBeenCalledWith(['1']);
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect((grid.vm as any).setCurrentPage).toHaveBeenCalledWith(1);
    expect((grid.vm as any).getCurrentPage()).toBe(1);
  });

  it('清空全部日志时传出范围警示并清理选中', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);
    (grid.vm as any).emitCheckboxChange([failedRow()]);
    await nextTick();

    await findButton(wrapper, '清空').trigger('click');
    expect(deleteModal).toHaveBeenCalledTimes(1);
    const options = firstCallArg(deleteModal) as any;
    expect(options.warningText).toContain('不受筛选影响');

    await options.onValidated();
    await flushPromises();
    expect(api.loginInfoClean).toHaveBeenCalledTimes(1);
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
  });

  it('解锁执行中重复确认只提交一次且按钮显示 loading', async () => {
    let resolveUnlock!: () => void;
    api.userUnlock.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          resolveUnlock = resolve;
        }),
    );
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);
    (grid.vm as any).emitCheckboxChange([failedRow()]);
    await nextTick();

    await findButton(wrapper, '解锁').trigger('click');
    const confirmConfig = firstCallArg(modalConfirm) as any;
    const first = confirmConfig.onOk();
    await nextTick();
    expect(api.userUnlock).toHaveBeenCalledTimes(1);
    expect(findButton(wrapper, '解锁').attributes('data-loading')).toBe('true');

    const second = confirmConfig.onOk();
    expect(api.userUnlock).toHaveBeenCalledTimes(1);

    resolveUnlock();
    await Promise.all([first, second]);
    await flushPromises();
    expect(findButton(wrapper, '解锁').attributes('data-loading')).toBe(
      'false',
    );
  });
});
