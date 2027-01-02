<script setup lang="ts">
import type { ToolTableHandle } from './use-tool-page';

import { h, useTemplateRef } from 'vue';

import { Page } from '@/components';
import { ReloadOutlined } from '@antdv-next/icons';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { Button, Popover, Segmented } from 'antdv-next';

import RoleToolAssignment from './role-tool-assignment.vue';
import ToolBatchGrantModal from './tool-batch-grant-modal.vue';
import ToolCardGrid from './tool-card-grid.vue';
import ToolFilterBar from './tool-filter-bar.vue';
import ToolGrantDrawer from './tool-grant-drawer.vue';
import ToolTable from './tool-table.vue';
import { useToolPage } from './use-tool-page';

const tableRef = useTemplateRef<ToolTableHandle>('tableRef');
const {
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
} = useToolPage(() => tableRef.value ?? null);
</script>

<template>
  <Page
    :auto-content-height="true"
    :description="$t('pages.ai.tool.subtitle')"
    :title="$t('pages.ai.tool.title')"
  >
    <template #extra>
      <div class="flex items-center gap-3">
        <Segmented
          v-model:value="modeModel"
          data-testid="tool-mode"
          :options="modeChoices"
        />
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
      </div>
    </template>

    <div class="flex h-full min-h-0 flex-col gap-3">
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
          <ToolTable
            v-if="viewMode === 'table'"
            ref="tableRef"
            :actions-for="rowActions"
            :can-edit="canEditTool"
            :filtered-pending="filteredPending"
            :filtered-total="filteredTotal"
            :filters="filters"
            :get-local-page="getLocalPage"
            :is-selected="isSelected"
            :on-error="handleLoadError"
            :on-page-change="handleTablePageChange"
            :toggle-selection="toggleSelection"
          />
          <ToolCardGrid
            v-else
            :actions-for="rowActions"
            :can-edit="canEditTool"
            :filtered="filtersActive"
            :filtered-pending="filteredPending"
            :filtered-total="filteredTotal"
            :filters="filters"
            :group-counts="groupCounts"
            :is-selected="isSelected"
            :page-num="page.pageNum"
            :page-size="page.pageSize"
            :refreshing="refreshing"
            :rows="cardRows"
            :status="panelStatus"
            :total="cardTotal"
            @clean-invalid="openGrantDrawer"
            @clear-filters="clearFilters"
            @detail="openDetailDrawer"
            @retry="() => refresh()"
            @toggle-select="toggleSelection"
            @update:page-num="onPanelPageChange"
            @update:page-size="onPanelPageSizeChange"
          />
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
