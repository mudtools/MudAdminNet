import { defineComponent, h, onMounted, ref, shallowRef } from 'vue';

/**
 * 文档模块页面测试用的 VxeGrid 轻量桩。
 *
 * 只实现页面实际依赖的部分：首次挂载执行 proxy 查询、渲染行与列插槽、
 * 以及提交 / 选中相关方法。真实 vxe-table 依赖偏好管理器注入，测试环境
 * 不装载，因此页面测试统一用本桩替换。
 */
export const VxeGridStub = defineComponent({
  name: 'VxeGrid',
  inheritAttrs: false,
  setup(_props, { attrs, expose, slots }) {
    const config = attrs as Record<string, any>;
    const rows = ref<any[]>([]);
    const checked = shallowRef<any[]>([]);
    const page = {
      currentPage: config.pagerConfig?.currentPage ?? 1,
      pageSize: config.pagerConfig?.pageSize ?? 10,
    };

    async function setPageSize(size: number) {
      page.pageSize = size;
    }

    async function setCurrentPage(current: number) {
      page.currentPage = Math.max(1, Math.floor(current) || 1);
    }

    function getCurrentPage() {
      return page.currentPage;
    }

    function getPageSize() {
      return page.pageSize;
    }

    async function load(formValues?: unknown) {
      const ajax = config.proxyConfig?.ajax;
      if (!ajax?.query) {
        return;
      }
      const result = await ajax.query({ page }, formValues ?? {});
      rows.value = result?.rows ?? [];
      ajax.querySuccess?.(result);
    }

    function commitProxy(code: string, params: Record<string, any> = {}) {
      if (code === 'reload') {
        page.currentPage = 1;
      }
      return load(params);
    }

    function getCheckboxRecords() {
      return checked.value;
    }

    function getCheckboxReserveRecords() {
      return [];
    }

    function setCheckboxRow(row: any, value: boolean) {
      const exists = checked.value.includes(row);
      if (value && !exists) {
        checked.value = [...checked.value, row];
      } else if (!value && exists) {
        checked.value = checked.value.filter((item) => item !== row);
      }
    }

    function clearCheckboxRow() {
      checked.value = [];
    }

    function clearCheckboxReserve() {}

    function getData() {
      return rows.value;
    }

    /** 对应真实 VxeGrid 的手动灌数据（无 proxyConfig 的页面使用） */
    function loadData(data: any[]) {
      rows.value = data ?? [];
    }

    function setAllTreeExpand() {}

    function setTreeExpand() {}

    expose({
      clearCheckboxReserve,
      clearCheckboxRow,
      commitProxy,
      getCheckboxRecords,
      getCheckboxReserveRecords,
      getCurrentPage,
      getData,
      getPageSize,
      loadData,
      setAllTreeExpand,
      setCheckboxRow,
      setCurrentPage,
      setPageSize,
      setTreeExpand,
    });

    function renderCell(column: any, row: any) {
      const slotName = column.slots?.default;
      if (typeof slotName === 'string') {
        const slot = slots[slotName];
        if (slot) {
          return slot({ row });
        }
      }
      if (typeof slotName === 'function') {
        return slotName({ row });
      }
      return row[column.field] ?? '';
    }

    onMounted(() => {
      void load();
    });

    return () =>
      h('div', [
        h('div', { class: 'grid-toolbar' }, [
          slots['toolbar-left']?.(),
          slots['toolbar-right']?.(),
        ]),
        ...(rows.value.length === 0 && slots.empty ? [slots.empty()] : []),
        ...rows.value.map((row, index) =>
          h(
            'div',
            {
              class: 'row',
              'data-row': index,
              onClick: () => config.onCellClick?.({ row }),
            },
            (config.columns ?? [])
              .filter((column: any) => column.type !== 'checkbox')
              .map((column: any) => h('span', renderCell(column, row))),
          ),
        ),
      ]);
  },
});
