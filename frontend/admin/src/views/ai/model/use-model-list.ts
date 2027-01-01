import type { AiModel, AiModelType } from '@/api/ai/model/model';
import type { VxeTableSearchFormInstance } from '@/components/vxe-table';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { Ref } from 'vue';

import { computed, nextTick, ref, useTemplateRef } from 'vue';

import { aiModelList } from '@/api/ai/model';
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

export type ModelTranslator = (
  key: string,
  params?: Record<string, number | string>,
) => string;

export interface ModelListStateOptions {
  searchFormRef: Ref<undefined | VxeTableSearchFormInstance>;
  t: ModelTranslator;
}

/**
 * 模型列表的表格配置、卡片/表格双视图查询、跨页选中与分页面板事件。
 * 独立成组合式函数以把页面脚本控制在结构预算内。
 */
export function useModelListState(options: ModelListStateOptions) {
  const { searchFormRef, t } = options;
  const tableRef = useTemplateRef<VxeGridInstance<AiModel>>('tableRef');
  const tableLoading = ref(false);
  /** 表格视图总记录数（卡片视图取 cardTotal） */
  const tableTotal = ref(0);
  /**
   * 是否存在启用的对话模型：没有 Chat 时 AI 助手不可用，需在看板上提示。
   * 初值 null 表示尚未查到（未知），只在确实为 false 时才弹提示，避免查询失败被当成缺失
   */
  const hasEnabledChatModel = ref<boolean | null>(null);

  /** 卡片与表格共用选中态：切换视图不清空已勾选模型 */
  const selectedMap = ref<Map<string, AiModel>>(new Map());
  const selectedRows = computed(() => [...selectedMap.value.values()]);
  const hasSelection = computed(() => selectedMap.value.size > 0);

  const gridOptions = withDefaultVxeGridOptions<AiModel>({
    checkboxConfig: { highlight: true, reserve: true },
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
            const [resp, chatPage] = await Promise.all([
              aiModelList({
                pageNum: page.currentPage,
                pageSize: page.pageSize,
                ...values,
              }),
              // 附带一次轻量查询：只关心"是否存在启用的 Chat 模型"
              aiModelList({
                pageNum: 1,
                pageSize: 1,
                modelType: 'Chat',
                status: '0',
              }).catch(() => null),
            ]);
            // 附加查询失败时不要误报"缺少对话模型"
            if (chatPage) {
              hasEnabledChatModel.value = (chatPage.total ?? 0) > 0;
            }
            tableTotal.value = resp?.total ?? 0;
            handleTablePageChange({
              pageNum: page.currentPage,
              pageSize: page.pageSize,
            });
            return resp;
          } finally {
            tableLoading.value = false;
          }
        },
        querySuccess: () => {
          nextTick(syncCheckboxFromSelection);
        },
      },
    },
    rowConfig: { keyField: 'id' },
    toolbarConfig: {
      slots: { buttons: 'toolbar-left' },
    },
    id: 'system-ai-model-index',
  });

  const { query, reload } = useTableQuery(
    searchFormRef,
    tableRef,
    () => void nextTick(syncCheckboxFromSelection),
  );

  const gridEvents: VxeGridListeners = {
    checkboxAll: (params: { records?: AiModel[] }) => {
      const pageRows = (tableRef.value?.getData() ?? []) as AiModel[];
      const checked = new Set(
        (params.records ?? []).map((row) => String(row.id)),
      );
      for (const row of pageRows) {
        setSelected(row, checked.has(String(row.id)));
      }
    },
    checkboxChange: (params: { checked?: boolean; row?: AiModel }) => {
      if (params.row) {
        setSelected(params.row, Boolean(params.checked));
      }
    },
  };

  /**
   * 卡片与表格共用同一份查询条件：表格走 vxe 代理查询，卡片走分页请求。
   * 卡片取数附带一次轻量查询判断是否缺少启用的对话模型，与表格视图保持一致。
   */
  const dual = useDualViewList<AiModel>({
    // 记住上次选择的视图模式（卡片 / 表格）
    persistKey: 'ai-model',
    buildQuery: (values, page) => {
      const keyword = String(values.keyword ?? '').trim();
      return {
        keyword: keyword || undefined,
        modelType: (values.modelType || undefined) as AiModelType | undefined,
        pageNum: page.pageNum,
        pageSize: page.pageSize,
        status: (values.status || undefined) as string | undefined,
      };
    },
    fetch: async (params) => {
      const [resp] = await Promise.all([
        aiModelList(params),
        aiModelList({
          pageNum: 1,
          pageSize: 1,
          modelType: 'Chat',
          status: '0',
        })
          .then((page) => {
            hasEnabledChatModel.value = (page.total ?? 0) > 0;
          })
          .catch(() => {
            // 附加查询失败时不要误报"缺少对话模型"
          }),
      ]);
      return resp;
    },
    onError: () => window.message.error(t('pages.ai.model.listLoadFailed')),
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
      getCheckedKeys: () => {
        const grid = tableRef.value;
        if (!grid) {
          return [];
        }
        return [
          ...((grid.getCheckboxRecords() ?? []) as AiModel[]),
          ...((grid.getCheckboxReserveRecords() ?? []) as AiModel[]),
        ].map((row) => String(row.id));
      },
    },
  });

  const {
    cardRows,
    cardTotal,
    viewMode,
    page,
    refreshing,
    currentValues,
    refresh,
    handleSearchSubmit,
    handleSearchReset,
    handleCardPageChange,
    handleTablePageChange,
    isSelected: isKeySelected,
    setViewMode,
    toggleSelection,
    clearSelection: clearKeySelection,
  } = dual;

  const totalCount = computed(() =>
    viewMode.value === 'table' ? tableTotal.value : cardTotal.value,
  );
  const panelStatus = computed<'error' | 'loading' | 'success'>(() =>
    dual.status.value === 'idle' ? 'success' : dual.status.value,
  );

  /** 本次查询是否带筛选条件：空态引导据此区分"从未配置"与"筛选无结果" */
  const filtersActive = computed(() => {
    const values = currentValues.value;
    return Boolean(values.keyword || values.status || values.modelType);
  });

  function setSelected(record: AiModel, checked: boolean) {
    const key = String(record.id);
    const next = new Map(selectedMap.value);
    if (checked) {
      next.set(key, record);
    } else {
      next.delete(key);
    }
    selectedMap.value = next;
    toggleSelection(key, checked);
  }

  function isSelected(record: AiModel) {
    return isKeySelected(String(record.id));
  }

  function clearSelection() {
    selectedMap.value = new Map();
    clearKeySelection();
    tableRef.value?.clearCheckboxRow();
    tableRef.value?.clearCheckboxReserve();
  }

  /** 切回表格/翻页后，按共享选中态回填勾选框（含跨页保留行） */
  function syncCheckboxFromSelection() {
    const table = tableRef.value;
    if (!table) {
      return;
    }
    for (const row of (table.getData() ?? []) as AiModel[]) {
      table.setCheckboxRow(row, isSelected(row));
    }
  }

  async function onSearchSubmit(values: Record<string, any>) {
    clearSelection();
    await handleSearchSubmit(values);
  }

  async function onSearchReset() {
    clearSelection();
    await handleSearchReset();
  }

  async function handleClearFilters() {
    searchFormRef.value?.resetFields?.();
    await onSearchReset();
  }

  function onPanelPageChange(nextPageNum: number) {
    if (nextPageNum !== page.pageNum) {
      void handleCardPageChange(nextPageNum, page.pageSize);
    }
  }

  function onPanelPageSizeChange(size: number) {
    if (size !== page.pageSize) {
      void handleCardPageChange(1, size);
    }
  }

  function onGridPageChange(params: { currentPage: number; pageSize: number }) {
    handleTablePageChange({
      pageNum: params.currentPage,
      pageSize: params.pageSize,
    });
  }

  return {
    cardRows,
    cardTotal,
    clearSelection,
    filtersActive,
    gridEvents,
    gridOptions,
    handleClearFilters,
    hasEnabledChatModel,
    hasSelection,
    isSelected,
    onGridPageChange,
    onPanelPageChange,
    onPanelPageSizeChange,
    onSearchReset,
    onSearchSubmit,
    page,
    panelStatus,
    query,
    refresh,
    refreshing,
    selectedRows,
    setSelected,
    setViewMode,
    tableLoading,
    tableRef,
    totalCount,
    viewMode,
  };
}
