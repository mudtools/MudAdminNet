import type { AiAgent } from '@/api/ai/agent/model';
import type { VxeTableSearchFormInstance } from '@/components/vxe-table';
import type { VxeGridInstance } from 'vxe-table';

import type { Ref } from 'vue';

import type { AgentTranslator } from './agent-actions';

import { computed } from 'vue';

import { aiAgentList } from '@/api/ai/agent';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  tablePagerDefaults,
  useDualViewList,
} from '@mud/ui/grid/use-dual-view-list';

import { columns } from './data';

export interface AgentListStateOptions {
  searchFormRef: Ref<undefined | VxeTableSearchFormInstance>;
  tableLoading: Ref<boolean>;
  tableRef: Ref<null | undefined | VxeGridInstance<AiAgent>>;
  t: AgentTranslator;
}

/**
 * 智能体列表的表格配置、卡片/表格双视图查询与分页面板事件。
 * 独立成组合式函数以把页面脚本控制在结构预算内。
 */
export function useAgentListState(options: AgentListStateOptions) {
  const { searchFormRef, tableLoading, tableRef, t } = options;

  const gridOptions = withDefaultVxeGridOptions<AiAgent>({
    columns,
    height: 'auto',
    keepSource: true,
    pagerConfig: { ...tablePagerDefaults },
    proxyConfig: {
      showLoading: false,
      ajax: {
        query: async ({ page }, formValues) => {
          const values = await resolveQueryFormValues(
            searchFormRef,
            formValues,
          );
          tableLoading.value = true;
          try {
            return await aiAgentList({
              pageNum: page.currentPage,
              pageSize: page.pageSize,
              ...values,
            });
          } finally {
            tableLoading.value = false;
          }
        },
      },
    },
    rowConfig: { keyField: 'id' },
    toolbarConfig: { slots: { buttons: 'toolbar-left' } },
    id: 'ai-agent-index',
  });

  const { query, reload } = useTableQuery(searchFormRef, tableRef);

  /** 卡片与表格共用同一份筛选条件；表格侧交给 vxe 代理查询 */
  const dual = useDualViewList<AiAgent>({
    buildQuery: (values, page) => {
      const keyword = String(values.keyword ?? '').trim();
      return {
        keyword: keyword || undefined,
        pageNum: page.pageNum,
        pageSize: page.pageSize,
        status: (values.status || undefined) as string | undefined,
      };
    },
    fetch: (params) => aiAgentList(params),
    onError: () => window.message.error(t('pages.ai.agent.listLoadFailed')),
    table: {
      refresh: () => query(),
      search: (values) => reload(values),
      queryAtPage: async (values, target) => {
        const grid = tableRef.value;
        if (!grid) {
          return;
        }
        await grid.setPageSize(target.pageSize);
        await grid.setCurrentPage(target.pageNum);
        await grid.commitProxy('query', values);
      },
      getPage: () => {
        const grid = tableRef.value;
        if (!grid) {
          return undefined;
        }
        return {
          pageNum: grid.getCurrentPage(),
          pageSize: grid.getPageSize(),
        };
      },
    },
  });

  const panelStatus = computed<'error' | 'loading' | 'success'>(() =>
    dual.status.value === 'idle' ? 'success' : dual.status.value,
  );
  const filtersActive = computed(
    () =>
      Boolean(dual.currentValues.value.keyword) ||
      Boolean(dual.currentValues.value.status),
  );

  async function handleClearFilters() {
    searchFormRef.value?.resetFields?.();
    await dual.handleSearchReset();
  }

  function onPanelPageChange(nextPageNum: number) {
    if (nextPageNum !== dual.page.pageNum) {
      void dual.handleCardPageChange(nextPageNum, dual.page.pageSize);
    }
  }

  function onPanelPageSizeChange(size: number) {
    if (size !== dual.page.pageSize) {
      void dual.handleCardPageChange(1, size);
    }
  }

  function onGridPageChange(params: { currentPage: number; pageSize: number }) {
    dual.handleTablePageChange({
      pageNum: params.currentPage,
      pageSize: params.pageSize,
    });
  }

  return {
    ...dual,
    filtersActive,
    gridOptions,
    handleClearFilters,
    onGridPageChange,
    onPanelPageChange,
    onPanelPageSizeChange,
    panelStatus,
  };
}
