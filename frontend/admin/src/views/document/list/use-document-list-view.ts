import type { DocumentItem } from '@/api/document/model';
import type { VxeTableSearchFormInstance } from '@/components/vxe-table';
import type { VxeGridInstance } from 'vxe-table';

import type { Ref } from 'vue';

import { computed, nextTick, ref } from 'vue';

import { documentList } from '@/api/document';
import { useTableQuery } from '@/components/vxe-table';
import { errorMessage } from '@/views/document/shared';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useMudI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

import { createDocumentListGridOptions } from './document-list-grid';
import { buildDocumentQuery } from './document-list-model';

export interface DocumentListViewOptions {
  canList: boolean;
  searchFormRef: Ref<undefined | VxeTableSearchFormInstance>;
  tableRef: Ref<null | undefined | VxeGridInstance<DocumentItem>>;
  /** 表格进入/查询完成后按共享选中态回填勾选框 */
  syncCheckbox: () => void;
}

/**
 * 文档列表的表格配置、卡片/表格双视图查询与分页面板事件。
 * 独立成组合式函数以把页面脚本控制在结构预算内。
 */
export function useDocumentListView(options: DocumentListViewOptions) {
  const { canList, searchFormRef, tableRef, syncCheckbox } = options;
  const { t } = useMudI18n();
  const tableLoading = ref(false);

  const syncChecked = () => {
    void nextTick(syncCheckbox);
  };

  const gridOptions = createDocumentListGridOptions({
    searchFormRef,
    syncChecked,
    tableLoading,
  });

  const { query, reload } = useTableQuery(searchFormRef, tableRef, syncChecked);

  const dual = useDualViewList<DocumentItem>({
    buildQuery: buildDocumentQuery,
    fetch: async (params) => {
      if (!canList) {
        return { rows: [], total: 0 };
      }
      return documentList(params);
    },
    onError: (caught) => {
      message.error(errorMessage(caught, t('pages.document.list.loadFailed')));
    },
    onViewChange: async (mode) => {
      if (mode === 'table') {
        await nextTick();
        syncCheckbox();
      }
    },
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
  const filtersActive = computed(() => {
    const values = dual.currentValues.value;
    const tagIds = Array.isArray(values.tagIds) ? values.tagIds : [];
    return Boolean(
      String(values.keyword ?? '').trim() ||
      tagIds.length ||
      (values.categoryId && values.categoryId !== 'ALL') ||
      values.status,
    );
  });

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
    tableLoading,
  };
}
