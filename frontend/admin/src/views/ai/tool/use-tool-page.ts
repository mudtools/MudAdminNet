import type { AiToolItem } from '@/api/ai/tool/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';
import type { DualViewPageParams } from '@mud/ui/grid/use-dual-view-list';

import type { ToolTranslator } from './tool-actions';
import type { ToolFilterState } from './tool-filter';

import { computed, h, nextTick, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { getAiToolList } from '@/api/ai/tool';
import { useAccess } from '@/components/access';
import { TeamOutlined, ToolOutlined } from '@antdv-next/icons';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';

import { createToolActions } from './tool-actions';
import {
  availableEffectKinds,
  countPendingSuperAdmin,
  countToolGroups,
  countToolsByCategory,
  createDefaultToolFilters,
  hasActiveToolFilters,
  normalizeToolFilters,
  selectToolItems,
  toolFiltersFromQuery,
} from './tool-filter';
import { replaceFilterQuery } from './tool-query-sync';
import { useToolBatch } from './use-tool-batch';

export interface ToolTableHandle {
  clearCheckboxes: () => void;
  getPage: () => DualViewPageParams | undefined;
  queryAtPage: (
    values: Record<string, any>,
    page: DualViewPageParams,
  ) => Promise<void>;
  refresh: (values?: Record<string, any>) => Promise<void>;
  search: (values?: Record<string, any>) => Promise<void>;
}

export function useToolPage(getTable: () => null | ToolTableHandle) {
  const { t } = useI18n() as unknown as { t: ToolTranslator };
  const route = useRoute();
  const router = useRouter();
  const { hasAccessByCodes } = useAccess();
  const canEditTool = hasAccessByCodes(['ai:tool:edit']);

  const allItems = ref<AiToolItem[]>([]);
  const filters = ref<ToolFilterState>(
    toolFiltersFromQuery(route.query as Record<string, unknown>),
  );
  const reconciling = ref(false);

  const mode = ref<'role' | 'tool'>('tool');
  const roleDirty = ref(false);
  const roleSaving = ref(false);
  const drawerOpen = ref(false);
  const drawerToolKey = ref<null | string>(null);
  const drawerInitialTab = ref<'detail' | 'grant'>('grant');

  async function loadAllTools() {
    const result = await getAiToolList();
    const items = result?.items ?? [];
    allItems.value = items;
    return items;
  }

  function errorText(caught: unknown, fallback: string) {
    return caught instanceof Error && caught.message
      ? caught.message
      : fallback;
  }

  function handleLoadError(caught: unknown) {
    if (reconciling.value) {
      window.message.warning(t('pages.ai.tool.page.reconciledFailed'));
      return;
    }
    window.message.error(errorText(caught, t('pages.ai.tool.page.loadFailed')));
  }

  const {
    viewMode,
    page,
    cardRows,
    cardTotal,
    status,
    refreshing,
    currentValues,
    selectedKeys,
    refresh,
    handleCardPageChange,
    handleTablePageChange,
    setViewMode,
    toggleSelection,
    clearSelection,
    isSelected,
    getLocalPage,
    ensureLoaded,
    handleSearchSubmit,
  } = useDualViewList<AiToolItem>({
    listAll: loadAllTools,
    localFilter: (rows, values) => selectToolItems(rows, values),
    onError: handleLoadError,
    persistKey: 'ai-tool',
    table: {
      getPage: () => getTable()?.getPage(),
      queryAtPage: async (values, target) => {
        const table = getTable();
        if (table) {
          await table.queryAtPage(values, target);
        }
      },
      refresh: async () => {
        const table = getTable();
        if (table) {
          await table.refresh({ ...filters.value });
        }
      },
      search: async (values) => {
        const table = getTable();
        if (table) {
          await table.search(values);
        }
      },
    },
  });

  if (hasActiveToolFilters(filters.value)) {
    currentValues.value = { ...filters.value };
  }

  const panelStatus = computed<'error' | 'loading' | 'success'>(() =>
    status.value === 'idle' ? 'success' : status.value,
  );
  const filtersActive = computed(() => hasActiveToolFilters(filters.value));
  const filteredItems = computed(() =>
    selectToolItems(allItems.value, filters.value),
  );
  const filteredTotal = computed(() => filteredItems.value.length);
  const filteredPending = computed(() =>
    countPendingSuperAdmin(filteredItems.value),
  );
  const categoryCounts = computed(() =>
    countToolsByCategory(allItems.value, filters.value),
  );
  const effectKinds = computed(() => availableEffectKinds(allItems.value));
  const groupCounts = computed(() =>
    countToolGroups(filteredItems.value, filters.value.category),
  );
  const drawerTool = computed(
    () =>
      allItems.value.find((item) => item.toolKey === drawerToolKey.value) ??
      null,
  );
  const modeChoices = computed(() => [
    {
      icon: h(ToolOutlined),
      label: t('pages.ai.tool.modeTool'),
      value: 'tool',
    },
    {
      icon: h(TeamOutlined),
      label: t('pages.ai.tool.modeRole'),
      value: 'role',
    },
  ]);
  const modeModel = computed<string>({
    get: () => mode.value,
    set: (value) => {
      if (value === 'role' || value === 'tool') {
        requestModeChange(value);
      }
    },
  });

  async function applyFilters(next: ToolFilterState) {
    const normalized = normalizeToolFilters(next);
    filters.value = normalized;
    replaceFilterQuery(route, router, normalized);
    await handleSearchSubmit({ ...normalized });
  }

  async function clearFilters() {
    await applyFilters(createDefaultToolFilters());
  }

  async function reconcileAfterSave() {
    reconciling.value = true;
    try {
      await refresh({ silent: true });
    } finally {
      reconciling.value = false;
    }
  }

  function openGrantDrawer(record: AiToolItem) {
    drawerToolKey.value = record.toolKey;
    drawerInitialTab.value = 'grant';
    drawerOpen.value = true;
  }

  function openDetailDrawer(record: AiToolItem) {
    drawerToolKey.value = record.toolKey;
    drawerInitialTab.value = 'detail';
    drawerOpen.value = true;
  }

  function handleDrawerNavigate(target: 'agents' | 'mcp') {
    drawerOpen.value = false;
    void router.push(target === 'agents' ? '/ai/agent' : '/ai/mcp-server');
  }

  function rowActions(row: AiToolItem): CardActionItem[] {
    return createToolActions(row, {
      canEdit: canEditTool,
      onConfigure: openGrantDrawer,
      t,
    });
  }

  function clearSelectionAndCheckbox() {
    clearSelection();
    getTable()?.clearCheckboxes();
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

  const {
    batchAction,
    batchOpen,
    batchToolKeys,
    handleBatchSubmitted,
    openBatch,
  } = useToolBatch({
    allItems,
    clearSelectionAndCheckbox,
    isSelected,
    reconcileAfterSave,
    t,
    toggleSelection,
  });

  async function applyMode(next: 'role' | 'tool') {
    if (next === 'role') {
      try {
        await ensureLoaded(false);
      } catch (caught) {
        handleLoadError(caught);
        return;
      }
      clearSelectionAndCheckbox();
    }
    mode.value = next;
    roleDirty.value = false;
    if (next === 'tool' && viewMode.value === 'table') {
      await nextTick();
      await getTable()?.refresh({ ...filters.value });
    }
  }

  function requestModeChange(next: 'role' | 'tool') {
    if (next === mode.value || roleSaving.value) {
      return;
    }
    if (mode.value === 'role' && roleDirty.value) {
      window.modal.confirm({
        cancelText: t('pages.common.cancel'),
        content: t('pages.ai.tool.roleMode.unsavedContent'),
        okText: t('pages.common.confirm'),
        onOk: () => {
          void applyMode(next);
        },
        title: t('pages.ai.tool.roleMode.unsavedTitle'),
      });
      return;
    }
    void applyMode(next);
  }

  return {
    allItems,
    applyFilters,
    batchAction,
    batchOpen,
    batchToolKeys,
    canEditTool,
    cardRows,
    cardTotal,
    categoryCounts,
    clearFilters,
    clearSelectionAndCheckbox,
    drawerInitialTab,
    drawerOpen,
    drawerTool,
    effectKinds,
    filteredPending,
    filteredTotal,
    filters,
    filtersActive,
    getLocalPage,
    groupCounts,
    handleBatchSubmitted,
    handleDrawerNavigate,
    handleLoadError,
    handleTablePageChange,
    isSelected,
    mode,
    modeChoices,
    modeModel,
    onPanelPageChange,
    onPanelPageSizeChange,
    openBatch,
    openDetailDrawer,
    openGrantDrawer,
    page,
    panelStatus,
    reconcileAfterSave,
    refresh,
    refreshing,
    roleDirty,
    roleSaving,
    rowActions,
    selectedKeys,
    setViewMode,
    toggleSelection,
    viewMode,
  };
}
