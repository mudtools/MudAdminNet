import type { OperationLog } from '@/api/monitor/operlog/model';

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h, nextTick } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import OperationLogIndex from '../index.vue';

const api = vi.hoisted(() => ({
  operLogClean: vi.fn(),
  operLogDelete: vi.fn(),
  operLogExport: vi.fn(),
  operLogList: vi.fn(),
}));

const search = vi.hoisted(() => ({ values: {} as Record<string, any> }));
const modalConfirm = vi.hoisted(() => vi.fn());
const deleteModal = vi.hoisted(() => vi.fn());
const messageMock = vi.hoisted(() => ({ success: vi.fn(), warning: vi.fn() }));
const gridState = vi.hoisted(() => ({ page: 1, rows: [] as OperationLog[] }));
const gridHolder = vi.hoisted(() => ({ current: null as any }));
const exportState = vi.hoisted(() => ({ props: null as any }));

vi.mock('@/api/monitor/operlog', () => api);

vi.mock('@/utils/modal', () => ({ confirmDeleteModal: deleteModal }));

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    ExportButton: defineComponent({
      name: 'ExportButton',
      props: ['api', 'fileName', 'permission', 'params'],
      setup(props) {
        exportState.props = props;
        return () => h('div', { class: 'export-button' });
      },
    }),
    Page: defineComponent({
      name: 'PageStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    }),
    useVbenDrawer: () => [
      defineComponent({ name: 'DrawerStub', setup: () => () => null }),
      { open: vi.fn(), setData: vi.fn() },
    ],
  };
});

vi.mock('@/components/vxe-table', async () => {
  const { ref } = await import('vue');
  return {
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
    useTableSelection: (
      getTable: () => any,
      getRowKey: (row: any) => number | string,
    ) => {
      const checkedRows = ref<any[]>([]);
      function getCheckedRows() {
        const table = getTable();
        if (!table) {
          return [];
        }
        const map = new Map<string, any>();
        for (const row of [
          ...table.getCheckboxRecords(),
          ...table.getCheckboxReserveRecords(),
        ]) {
          map.set(String(getRowKey(row)), row);
        }
        return [...map.values()];
      }
      function syncCheckedRows() {
        checkedRows.value = getCheckedRows();
      }
      function clearSelection() {
        const table = getTable();
        table?.clearCheckboxRow();
        table?.clearCheckboxReserve();
        checkedRows.value = [];
      }
      return { checkedRows, getCheckedRows, syncCheckedRows, clearSelection };
    },
    withDefaultVxeGridOptions: (options: unknown) => options,
  };
});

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
  };
});

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return {
    ClearOutlined: icon,
    DeleteOutlined: icon,
  };
});

vi.mock('../operlog-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'OperlogSearchForm',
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

vi.mock('../operation-preview-drawer.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'OperationPreviewDrawerStub',
      setup: () => () => null,
    }),
  };
});

function row(operId: string): OperationLog {
  return {
    businessType: 1,
    clientKey: 'mud-admin-2026',
    costTime: 10,
    deviceType: 'pc',
    operId,
    operName: 'admin',
    status: 0,
    title: '用户管理',
  } as OperationLog;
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
  return mount(OperationLogIndex, {
    global: {
      components: {
        'action-button': defineComponent({
          name: 'ActionButtonStub',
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
  gridState.rows = [row('1'), row('2')];
  api.operLogList.mockImplementation(async () => ({
    rows: gridState.rows,
    total: gridState.rows.length,
  }));
  api.operLogDelete.mockResolvedValue(undefined);
  api.operLogClean.mockResolvedValue(undefined);
  deleteModal.mockImplementation(() => undefined);
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: messageMock,
  });
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: modalConfirm },
  });
});

describe('操作日志页面交互', () => {
  it('跨页重复选中按 operId 去重后提交，执行期间防重并显示 loading', async () => {
    let resolveDelete!: () => void;
    api.operLogDelete.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          resolveDelete = resolve;
        }),
    );
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);

    (grid.vm as any).emitCheckboxChange(
      [row('1'), row('2')],
      [row('1'), row('3')],
    );
    await nextTick();
    expect(findButton(wrapper, '删除').attributes('disabled')).toBeUndefined();

    await findButton(wrapper, '删除').trigger('click');
    const confirmConfig = firstCallArg(modalConfirm) as any;
    expect(confirmConfig.content).toContain('3');

    const first = confirmConfig.onOk();
    await nextTick();
    expect(api.operLogDelete).toHaveBeenCalledTimes(1);
    expect(api.operLogDelete).toHaveBeenCalledWith(['1', '2', '3']);
    expect(findButton(wrapper, '删除').attributes('data-loading')).toBe('true');
    expect(findButton(wrapper, '删除').attributes('disabled')).toBeDefined();

    const second = confirmConfig.onOk();
    expect(api.operLogDelete).toHaveBeenCalledTimes(1);

    resolveDelete();
    await Promise.all([first, second]);
    await flushPromises();

    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect((grid.vm as any).getCheckboxReserveRecords()).toEqual([]);
    expect(findButton(wrapper, '删除').attributes('data-loading')).toBe(
      'false',
    );
    expect(api.operLogList).toHaveBeenCalled();
  });

  it('删除末页最后一条后清理选中并回退上一页', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);

    gridState.rows = [row('9')];
    await (grid.vm as any).setCurrentPage(2);
    (grid.vm as any).emitCheckboxChange([row('9')]);
    await nextTick();
    api.operLogDelete.mockImplementationOnce(async () => {
      gridState.rows = [];
    });

    await findButton(wrapper, '删除').trigger('click');
    const confirmConfig = firstCallArg(modalConfirm) as any;
    await confirmConfig.onOk();
    await flushPromises();

    expect(api.operLogDelete).toHaveBeenCalledWith(['9']);
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect((grid.vm as any).setCurrentPage).toHaveBeenCalledWith(1);
    expect((grid.vm as any).getCurrentPage()).toBe(1);
  });

  it('搜索提交与重置清理选中，单字符关键词提示并从查询参数剔除', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);
    const searchForm = wrapper.findComponent({ name: 'OperlogSearchForm' });

    (grid.vm as any).emitCheckboxChange([row('1')], [row('1')]);
    await nextTick();
    searchForm.vm.$emit('submit', { keyword: 'a', status: 1 });
    await flushPromises();

    expect(messageMock.warning).toHaveBeenCalledWith('关键词至少输入 2 个字符');
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect((grid.vm as any).getCheckboxReserveRecords()).toEqual([]);
    const lastParams = api.operLogList.mock.calls.at(-1)?.[0];
    expect(lastParams.status).toBe(1);
    expect(lastParams.pageNum).toBe(1);
    expect(lastParams.keyword).toBeUndefined();

    (grid.vm as any).emitCheckboxChange([row('1')]);
    await nextTick();
    searchForm.vm.$emit('submit', { keyword: 'ab' });
    await flushPromises();
    expect(api.operLogList.mock.calls.at(-1)?.[0].keyword).toBe('ab');

    (grid.vm as any).emitCheckboxChange([row('1')]);
    await nextTick();
    searchForm.vm.$emit('reset');
    await flushPromises();
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect(findButton(wrapper, '删除').attributes('disabled')).toBeDefined();
  });

  it('清空全部日志传出确认文案与范围警示，执行期间防重并清理选中', async () => {
    let resolveClean!: () => void;
    api.operLogClean.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          resolveClean = resolve;
        }),
    );
    const wrapper = mountPage();
    await flushPromises();
    const grid = wrapper.findComponent(gridHolder.current);
    (grid.vm as any).emitCheckboxChange([row('1')]);
    await nextTick();

    await findButton(wrapper, '清空').trigger('click');
    expect(deleteModal).toHaveBeenCalledTimes(1);
    const options = firstCallArg(deleteModal) as any;
    expect(options.confirmText).toBe('清空');
    expect(options.warningText).toContain('不受筛选影响');

    const first = options.onValidated();
    await nextTick();
    expect(api.operLogClean).toHaveBeenCalledTimes(1);
    expect(findButton(wrapper, '清空').attributes('data-loading')).toBe('true');
    expect(findButton(wrapper, '清空').attributes('disabled')).toBeDefined();

    const second = options.onValidated();
    expect(api.operLogClean).toHaveBeenCalledTimes(1);

    resolveClean();
    await Promise.all([first, second]);
    await flushPromises();
    expect((grid.vm as any).getCheckboxRecords()).toEqual([]);
    expect(findButton(wrapper, '清空').attributes('data-loading')).toBe(
      'false',
    );
    expect(api.operLogList).toHaveBeenCalled();
  });

  it('导出参数统一经查询表单解析并剔除单字符关键词', async () => {
    const wrapper = mountPage();
    await flushPromises();
    expect(wrapper.find('.export-button').exists()).toBe(true);

    search.values = { clientKey: 'mud-admin-2026', keyword: 'x' };
    const params = await (exportState.props.params as any)();
    expect(params.clientKey).toBe('mud-admin-2026');
    expect(params.keyword).toBeUndefined();

    search.values = { keyword: 'ab' };
    const valid = await (exportState.props.params as any)();
    expect(valid.keyword).toBe('ab');
  });
});
