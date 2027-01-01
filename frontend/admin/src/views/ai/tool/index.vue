<script setup lang="ts">
import type { AiToolItem, AiToolRoleGrantItem } from '@/api/ai/tool/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';
import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps,
} from 'vxe-table';

import type { ToolFilterState } from './tool-filter';

import { computed, h, nextTick, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import { getAiToolList } from '@/api/ai/tool';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { ReloadOutlined } from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { CardActions, TagOverflowGroup } from '@mud/ui/business/entity-card';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import {
  tablePagerDefaults,
  useDualViewList,
} from '@mud/ui/grid/use-dual-view-list';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import {
  Button,
  Empty,
  Popover,
  Segmented,
  Space,
  Spin,
  Tag,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiToolCard from './ai-tool-card.vue';
import { columns } from './data';
import RoleToolAssignment from './role-tool-assignment.vue';
import { createToolActions, hasVisibleToolActions } from './tool-actions';
import ToolBatchGrantModal from './tool-batch-grant-modal.vue';
import {
  activeRoleCount,
  ALL_CATEGORY,
  availableEffectKinds,
  countPendingSuperAdmin,
  countToolsByCategory,
  createDefaultToolFilters,
  hasActiveToolFilters,
  invalidRoleGrants,
  MAX_BATCH_TOOLS,
  normalizeToolFilters,
  selectToolItems,
} from './tool-filter';
import ToolFilterBar from './tool-filter-bar.vue';
import ToolGrantDrawer from './tool-grant-drawer.vue';
import { categoryLabel, roleGrantLabel } from './tool-labels';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const router = useRouter();
const { hasAccessByCodes } = useAccess();
const canEditTool = hasAccessByCodes(['ai:tool:edit']);
const { copy } = useClipboard({ legacy: true });

const allItems = ref<AiToolItem[]>([]);
const filters = ref<ToolFilterState>(createDefaultToolFilters());
const tableRef = useTemplateRef<VxeGridInstance<AiToolItem>>('tableRef');
const tableLoading = ref(false);
const reconciling = ref(false);

const mode = ref<'role' | 'tool'>('tool');
const roleDirty = ref(false);
const roleSaving = ref(false);
const drawerOpen = ref(false);
const drawerToolKey = ref<null | string>(null);
const drawerInitialTab = ref<'detail' | 'grant'>('grant');
const batchOpen = ref(false);
const batchAction = ref<'add' | 'remove'>('add');
const batchToolKeys = ref<string[]>([]);

async function loadAllTools() {
  const result = await getAiToolList();
  const items = result?.items ?? [];
  allItems.value = items;
  return items;
}

function errorText(caught: unknown, fallback: string) {
  return caught instanceof Error && caught.message ? caught.message : fallback;
}

function handleLoadError(caught: unknown) {
  if (reconciling.value) {
    window.message.warning(t('pages.ai.tool.page.reconciledFailed'));
    return;
  }
  window.message.error(errorText(caught, t('pages.ai.tool.page.loadFailed')));
}

const gridColumns: VxeGridProps['columns'] = canEditTool
  ? [{ type: 'checkbox', width: 48 }, ...(columns ?? [])]
  : (columns ?? []);

const {
  viewMode,
  page,
  cardRows,
  cardTotal,
  status,
  refreshing,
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
    getPage: () => {
      const grid = tableRef.value;
      return grid
        ? { pageNum: grid.getCurrentPage(), pageSize: grid.getPageSize() }
        : undefined;
    },
    queryAtPage: async (values, target) => {
      const grid = tableRef.value;
      if (!grid) {
        return;
      }
      await grid.setPageSize(target.pageSize);
      await grid.setCurrentPage(target.pageNum);
      await grid.commitProxy('query', values);
    },
    refresh: async () => {
      await tableRef.value?.commitProxy('query', { ...filters.value });
    },
    search: async (values) => {
      await tableRef.value?.commitProxy('reload', values);
    },
  },
});

const panelStatus = computed<'error' | 'loading' | 'success'>(() =>
  status.value === 'idle' ? 'success' : status.value,
);
const filtersActive = computed(() => hasActiveToolFilters(filters.value));
const filteredItems = computed(() =>
  selectToolItems(allItems.value, filters.value),
);
const filteredPending = computed(() =>
  countPendingSuperAdmin(filteredItems.value),
);
const categoryCounts = computed(() =>
  countToolsByCategory(allItems.value, filters.value),
);
const effectKinds = computed(() => availableEffectKinds(allItems.value));
const drawerTool = computed(
  () =>
    allItems.value.find((item) => item.toolKey === drawerToolKey.value) ?? null,
);
const modeChoices = computed(() => [
  { label: t('pages.ai.tool.modeTool'), value: 'tool' },
  { label: t('pages.ai.tool.modeRole'), value: 'role' },
]);
const modeModel = computed<string>({
  get: () => mode.value,
  set: (value) => {
    if (value === 'role' || value === 'tool') {
      requestModeChange(value);
    }
  },
});

const gridOptions = withDefaultVxeGridOptions<AiToolItem>({
  checkboxConfig: { highlight: true, reserve: true },
  columns: gridColumns,
  height: 'auto',
  id: 'system-ai-tool-index',
  keepSource: true,
  pagerConfig: { ...tablePagerDefaults },
  proxyConfig: {
    ajax: {
      querySuccess: () => {
        void nextTick(syncCheckboxFromSelection);
      },
      query: async ({ page: current }) => {
        tableLoading.value = true;
        try {
          const resp = await getLocalPage({
            pageNum: current.currentPage,
            pageSize: current.pageSize,
          });
          handleTablePageChange({
            pageNum: current.currentPage,
            pageSize: current.pageSize,
          });
          return resp;
        } catch (caught) {
          handleLoadError(caught);
          return { rows: [], total: 0 };
        } finally {
          tableLoading.value = false;
        }
      },
    },
    showLoading: false,
  },
  rowConfig: { keyField: 'toolKey' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
});

const gridEvents: VxeGridListeners = {
  checkboxAll: (params: { records?: AiToolItem[] }) => {
    const pageRows = (tableRef.value?.getData() ?? []) as AiToolItem[];
    const checked = new Set((params.records ?? []).map((row) => row.toolKey));
    for (const row of pageRows) {
      toggleSelection(row.toolKey, checked.has(row.toolKey));
    }
  },
  checkboxChange: (params: { checked?: boolean; row?: AiToolItem }) => {
    if (params?.row) {
      toggleSelection(params.row.toolKey, Boolean(params.checked));
    }
  },
};

function syncCheckboxFromSelection() {
  const table = tableRef.value;
  if (!table) {
    return;
  }
  for (const row of (table.getData() ?? []) as AiToolItem[]) {
    table.setCheckboxRow(row, isSelected(row.toolKey));
  }
}

function clearSelectionAndCheckbox() {
  clearSelection();
  tableRef.value?.clearCheckboxRow?.();
  tableRef.value?.clearCheckboxReserve?.();
}

async function applyFilters(next: ToolFilterState) {
  filters.value = normalizeToolFilters(next);
  await handleSearchSubmit({ ...filters.value });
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

function rowRoleTags(row: AiToolItem) {
  return (row.roleGrants ?? []).map((grant: AiToolRoleGrantItem) => ({
    color: grant.state === 'enabled' ? undefined : 'orange',
    key: `${grant.roleId}-${grant.state}`,
    label: roleGrantLabel(t, grant),
  }));
}

async function copyToolIdentifier(name: string) {
  try {
    await copy(name);
    window.message.success(t('pages.ai.tool.card.copied'));
  } catch {
    window.message.error(t('pages.ai.tool.card.copyFailed'));
  }
}

function groupingEnabled() {
  return (
    viewMode.value === 'card' &&
    filters.value.sort === 'default' &&
    (filters.value.category === ALL_CATEGORY ||
      filters.value.category === 'mcp')
  );
}

function groupKeyOf(item: AiToolItem) {
  return filters.value.category === 'mcp'
    ? (item.groupName ?? '')
    : item.categoryCode;
}

function groupLabelOf(item: AiToolItem) {
  if (filters.value.category === 'mcp') {
    return item.groupName || t('pages.ai.tool.drawer.noGroup');
  }
  return categoryLabel(t, item.categoryCode);
}

const groupCounts = computed(() => {
  const counts = new Map<string, number>();
  for (const entry of filteredItems.value) {
    const key = groupKeyOf(entry);
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  return counts;
});

function groupCountOf(item: AiToolItem) {
  return groupCounts.value.get(groupKeyOf(item)) ?? 0;
}

function showGroupHeader(record: AiToolItem, index: number) {
  if (!groupingEnabled()) {
    return false;
  }
  if (index === 0) {
    return true;
  }
  const previous = cardRows.value[index - 1];
  return !previous || groupKeyOf(previous) !== groupKeyOf(record);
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

function selectedToolItems() {
  return allItems.value.filter((item) => isSelected(item.toolKey));
}

function openBatch(action: 'add' | 'remove') {
  const selected = selectedToolItems();
  const grantableSelected = selected.filter((item) => item.requiresGrant);
  const skipped = selected.length - grantableSelected.length;
  if (skipped > 0) {
    window.message.warning(
      t('pages.ai.tool.batch.skippedBuiltin', { count: skipped }),
    );
    for (const item of selected) {
      if (!item.requiresGrant) {
        toggleSelection(item.toolKey, false);
      }
    }
  }
  if (grantableSelected.length === 0) {
    return;
  }
  if (grantableSelected.length > MAX_BATCH_TOOLS) {
    window.message.warning(
      t('pages.ai.tool.batch.limitExceeded', {
        count: grantableSelected.length,
      }),
    );
    return;
  }
  batchAction.value = action;
  batchToolKeys.value = grantableSelected.map((item) => item.toolKey);
  batchOpen.value = true;
}

async function handleBatchSubmitted() {
  clearSelectionAndCheckbox();
  await reconcileAfterSave();
}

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
    await tableRef.value?.commitProxy('query', { ...filters.value });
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
</script>

<template>
  <Page
    :auto-content-height="true"
    :description="$t('pages.ai.tool.subtitle')"
    :title="$t('pages.ai.tool.title')"
  >
    <template #extra>
      <Popover trigger="click">
        <template #title>{{ $t('pages.ai.tool.guideTitle') }}</template>
        <template #content>
          <div class="max-w-96 text-xs leading-5 whitespace-pre-line">
            {{ $t('pages.ai.tool.guideContent') }}
          </div>
        </template>
        <Button data-testid="tool-guide" size="small" type="text">
          {{ $t('pages.ai.tool.guideTitle') }}
        </Button>
      </Popover>
    </template>

    <div class="flex h-full min-h-0 flex-col gap-3">
      <div>
        <Segmented
          v-model:value="modeModel"
          data-testid="tool-mode"
          :options="modeChoices"
        />
      </div>

      <template v-if="mode === 'tool'">
        <ToolFilterBar
          :category-counts="categoryCounts"
          :effect-kinds="effectKinds"
          :filters="filters"
          @update:filters="applyFilters"
        >
          <template #toolbar>
            <ViewModeSwitch
              :model-value="viewMode"
              @update:model-value="setViewMode"
            />
            <Button
              data-testid="tool-refresh"
              :icon="h(ReloadOutlined)"
              @click="() => refresh()"
            >
              {{ $t('pages.common.refresh') }}
            </Button>
          </template>
        </ToolFilterBar>

        <div
          v-if="canEditTool && selectedKeys.length > 0"
          class="bg-card flex flex-wrap items-center gap-2 rounded-lg border px-4 py-2"
          data-testid="batch-bar"
        >
          <span class="text-sm">
            {{
              $t('pages.ai.tool.batch.selected', {
                count: selectedKeys.length,
              })
            }}
          </span>
          <span class="flex-1"></span>
          <Button size="small" @click="openBatch('add')">
            {{ $t('pages.ai.tool.batch.addToRole') }}
          </Button>
          <Button danger size="small" @click="openBatch('remove')">
            {{ $t('pages.ai.tool.batch.removeFromRole') }}
          </Button>
          <Button size="small" type="text" @click="clearSelectionAndCheckbox">
            {{ $t('pages.ai.tool.batch.cancelSelection') }}
          </Button>
        </div>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            v-if="viewMode === 'table'"
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
            @page-change="onGridPageChange"
          >
            <template #toolbar-left>
              <div class="flex items-center gap-3">
                <div class="text-[16px] font-medium">
                  {{ $t('pages.ai.tool.title') }}
                </div>
                <span
                  class="text-muted-foreground text-xs"
                  data-testid="tool-result-summary"
                >
                  {{
                    $t('pages.ai.tool.filter.resultSummary', {
                      pending: filteredPending,
                      total: filteredItems.length,
                    })
                  }}
                </span>
              </div>
            </template>
            <template #toolName="{ row }">
              <div class="flex flex-col">
                <span class="truncate">{{ row.displayName }}</span>
                <span
                  v-if="row.groupName"
                  class="text-muted-foreground truncate text-xs"
                >
                  {{ row.groupName }}
                </span>
              </div>
            </template>
            <template #toolIdentifier="{ row }">
              <span class="inline-flex items-center gap-1">
                <span class="font-mono text-xs">{{ row.name }}</span>
                <button
                  class="text-muted-foreground hover:text-foreground inline-flex cursor-pointer items-center"
                  :aria-label="$t('pages.ai.tool.card.copyIdentifier')"
                  type="button"
                  @click="copyToolIdentifier(row.name)"
                >
                  <IconifyIcon class="size-3.5" icon="lucide:copy" />
                </button>
              </span>
            </template>
            <template #source="{ row }">
              <Tag>{{ categoryLabel(t, row.categoryCode) }}</Tag>
            </template>
            <template #grantPolicy="{ row }">
              <Tag>
                {{
                  row.requiresGrant
                    ? $t('pages.ai.tool.table.policyRole')
                    : $t('pages.ai.tool.table.policyFree')
                }}
              </Tag>
            </template>
            <template #roles="{ row }">
              <span v-if="!row.requiresGrant" class="text-muted-foreground">
                {{ $t('pages.ai.tool.table.none') }}
              </span>
              <div v-else class="flex flex-wrap items-center gap-1.5">
                <span class="text-xs">
                  {{
                    activeRoleCount(row) === 0
                      ? $t('pages.ai.tool.status.grantedZero')
                      : $t('pages.ai.tool.status.grantedRoles', {
                          count: activeRoleCount(row),
                        })
                  }}
                </span>
                <TagOverflowGroup
                  v-if="rowRoleTags(row).length > 0"
                  :items="rowRoleTags(row)"
                  :max="2"
                />
                <Tag v-if="invalidRoleGrants(row).length > 0" color="orange">
                  {{
                    $t('pages.ai.tool.table.invalidShort', {
                      count: invalidRoleGrants(row).length,
                    })
                  }}
                </Tag>
              </div>
            </template>
            <template #action="{ row }">
              <Space v-if="hasVisibleToolActions(rowActions(row))">
                <CardActions :items="rowActions(row)" />
              </Space>
              <span v-else class="text-muted-foreground">
                {{ $t('pages.ai.tool.table.none') }}
              </span>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.tool.page.empty') }}
              </div>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <CardViewPanel
            v-else
            :empty-text="$t('pages.ai.tool.page.empty')"
            :error-message="
              cardRows.length > 0
                ? $t('pages.ai.tool.page.refreshFailed')
                : $t('pages.ai.tool.page.loadFailed')
            "
            :filtered="filtersActive"
            :page-num="page.pageNum"
            :page-size="page.pageSize"
            :refreshing="refreshing"
            row-key="toolKey"
            :rows="cardRows"
            :status="panelStatus"
            :total="cardTotal"
            @clear-filters="clearFilters"
            @retry="() => refresh()"
            @update:page-num="onPanelPageChange"
            @update:page-size="onPanelPageSizeChange"
          >
            <template #header>
              <div
                class="text-muted-foreground text-xs"
                data-testid="tool-result-summary"
              >
                {{
                  $t('pages.ai.tool.filter.resultSummary', {
                    pending: filteredPending,
                    total: filteredItems.length,
                  })
                }}
              </div>
            </template>
            <template #empty>
              <Empty
                :description="
                  filtersActive
                    ? $t('pages.common.noFilteredResults')
                    : $t('pages.ai.tool.page.emptyHint')
                "
              />
            </template>
            <template #default="{ record, index }">
              <div
                v-if="showGroupHeader(record, index)"
                class="text-muted-foreground flex items-center gap-2 pt-1 text-xs font-medium"
                :data-group-header="groupKeyOf(record)"
                style="grid-column: 1 / -1"
              >
                <span>{{ groupLabelOf(record) }}</span>
                <span>({{ groupCountOf(record) }})</span>
              </div>
              <AiToolCard
                :actions="rowActions(record)"
                :can-select="canEditTool && record.requiresGrant"
                :record="record"
                :selected="isSelected(record.toolKey)"
                @clean-invalid="openGrantDrawer(record)"
                @detail="openDetailDrawer(record)"
                @toggle-select="(key, checked) => toggleSelection(key, checked)"
              />
            </template>
          </CardViewPanel>
        </div>
      </template>

      <RoleToolAssignment
        v-else
        :can-edit="canEditTool"
        :tools="allItems"
        @busy="roleSaving = $event"
        @dirty="roleDirty = $event"
        @saved="reconcileAfterSave"
      />
    </div>

    <ToolGrantDrawer
      v-model:open="drawerOpen"
      :can-edit="canEditTool"
      :initial-tab="drawerInitialTab"
      :tool="drawerTool"
      @navigate="handleDrawerNavigate"
      @saved="reconcileAfterSave"
    />
    <ToolBatchGrantModal
      v-model:open="batchOpen"
      :action="batchAction"
      :tool-keys="batchToolKeys"
      @submitted="handleBatchSubmitted"
    />
  </Page>
</template>
