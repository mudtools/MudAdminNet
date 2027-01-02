<script setup lang="ts">
import type { AiModel, AiModelType } from '@/api/ai/model/model';
import type { VxeTableSearchFormInstance } from '@/components/vxe-table';
import type { CardActionItem } from '@mud/ui/business/entity-card';
import type { SwitchProps } from 'antdv-next';

import type { ModelActionHandlers } from './model-actions';

import { computed, h, ref } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiModelChangeStatus,
  aiModelRemove,
  aiModelSetDefault,
  aiModelTest,
} from '@/api/ai/model';
import { Page, useVbenDrawer } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import {
  BarChartOutlined,
  DeleteOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { YesNo } from '@mud/foundation';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { CardActions } from '@mud/ui/business/entity-card';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useI18n } from '@mud/ui/locales';
import { Button, Segmented, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiModelCard from './ai-model-card.vue';
import aiModelDrawer from './ai-model-drawer.vue';
import AiModelEmpty from './ai-model-empty.vue';
import AiModelSearchForm from './ai-model-search.vue';
import { createModelActions } from './model-actions';
import { showTestResult } from './test-result';
import { useModelListState } from './use-model-list';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const router = useRouter();
const searchFormRef = ref<VxeTableSearchFormInstance>();

const { hasAccessByCodes } = useAccess();
const canEditModel = hasAccessByCodes(['ai:model:edit']);
const canRemoveModel = hasAccessByCodes(['ai:model:remove']);

const {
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
} = useModelListState({ searchFormRef, t });

const [AiModelDrawer, drawerApi] = useVbenDrawer({
  connectedComponent: aiModelDrawer,
});

/** 卡片视图列数（仅卡片模式生效） */
const cardColumns = ref<string>('4');
const columnOptions = computed(() =>
  [3, 4].map((count) => ({
    label: t('pages.ai.model.columnCount', { count }),
    value: String(count),
  })),
);

/** 用量看板是独立页面（权限码 ai:usage:list），模型页只做跳转 */
function handleOpenUsage() {
  router.push('/ai-ops/usage');
}

function handleAdd() {
  drawerApi.setData({});
  drawerApi.open();
}

/** 空态引导：带上用途与 presetKey 打开抽屉，由抽屉自动套用该用途模板（用户只需补密钥） */
function handleAddWithPreset(presetKey: string, presetType: AiModelType) {
  drawerApi.setData({ presetKey, presetType });
  drawerApi.open();
}

function handleEdit(record: AiModel) {
  drawerApi.setData({ id: record.id });
  drawerApi.open();
}

async function handleSetDefault(row: AiModel) {
  await aiModelSetDefault(row.id);
  await refresh();
}

async function handleTest(row: AiModel) {
  // 只带 id：测试已落库配置（保存前测草稿走抽屉里的「测试连接」）
  const result = await aiModelTest({
    id: row.id,
    timeoutSeconds: row.timeoutSeconds,
  });
  showTestResult(result);
}

async function handleDelete(row: AiModel) {
  await aiModelRemove([row.id]);
  tableRef.value?.setCheckboxRow(row, false);
  setSelected(row, false);
  await refresh();
}

function handleMultiDelete() {
  const rows = selectedRows.value;
  if (rows.length === 0) {
    return;
  }
  if (rows.some((row) => row.isDefault === YesNo.Yes)) {
    window.message.warning(t('pages.ai.model.multiDeleteDefaultBlocked'));
    return;
  }
  const ids = rows.map((row) => row.id);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await aiModelRemove(ids);
      clearSelection();
      await refresh();
    },
  });
}

async function handleChangeStatus(
  checked: SwitchProps['checked'],
  row: AiModel,
) {
  // 停用前提示影响：引用该模型的智能体与降级链会不可用
  if (!checked) {
    const proceed = await new Promise<boolean>((resolve) => {
      window.modal.confirm({
        zIndex: 3000,
        title: t('pages.ai.model.disableConfirmTitle'),
        content: t('pages.ai.model.disableConfirmContent'),
        onOk: () => resolve(true),
        onCancel: () => resolve(false),
      });
    });
    if (!proceed) {
      await refresh();
      return;
    }
  }
  await aiModelChangeStatus({
    id: row.id,
    status: checked ? '0' : '1',
  });
}

const modelActionHandlers: ModelActionHandlers = {
  canEdit: canEditModel,
  canRemove: canRemoveModel,
  onDelete: handleDelete,
  onEdit: handleEdit,
  onSetDefault: handleSetDefault,
  onTest: handleTest,
  t,
};

function rowActions(row: AiModel): CardActionItem[] {
  return createModelActions(row, modelActionHandlers);
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="300"
      size="large"
      :spinning="tableLoading"
    >
      <div class="flex h-full flex-col gap-3">
        <AiModelSearchForm
          ref="searchFormRef"
          @reset="onSearchReset"
          @submit="onSearchSubmit"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <ViewModeSwitch
                :model-value="viewMode"
                @update:model-value="setViewMode"
              />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Segmented
                v-if="viewMode === 'card'"
                v-model:value="cardColumns"
                :options="columnOptions"
              />
              <Button
                v-access:code="['ai:model:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </Button>
              <Button
                v-access:code="['ai:usage:list']"
                :icon="h(BarChartOutlined)"
                @click="handleOpenUsage"
              >
                {{ $t('pages.ai.model.usageAnalysis') }}
              </Button>
              <Button
                v-access:code="['ai:model:remove']"
                :icon="h(DeleteOutlined)"
                danger
                :disabled="!hasSelection"
                type="primary"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </Button>
              <span class="text-muted-foreground shrink-0 text-xs">
                {{
                  $t('pages.ai.model.selectedCount', {
                    count: selectedRows.length,
                  })
                }}
              </span>
            </div>
          </template>
        </AiModelSearchForm>
        <div
          v-if="totalCount > 0 && hasEnabledChatModel === false"
          class="border-warning/30 bg-warning/10 text-warning flex flex-wrap items-center justify-between gap-2 rounded-lg border px-4 py-2 text-sm"
        >
          <span>{{ $t('pages.ai.model.missingChatModel') }}</span>
          <a-button
            v-access:code="['ai:model:add']"
            size="small"
            type="primary"
            @click="handleAddWithPreset('deepseek', 'Chat')"
          >
            {{ $t('pages.ai.model.addChatModel') }}
          </a-button>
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
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.model.listTitle') }}
              </div>
            </template>
            <template #empty>
              <AiModelEmpty
                :filters-active="filtersActive"
                :total-count="totalCount"
                @preset="handleAddWithPreset"
              />
            </template>
            <template #status="{ row }">
              <ApiSwitch
                :api="(checked) => handleChangeStatus(checked, row)"
                :checked-text="$t('pages.common.enable')"
                :disabled="
                  !hasAccessByCodes(['ai:model:edit']) ||
                  row.isDefault === YesNo.Yes
                "
                :value="row.status === '0'"
                :un-checked-text="$t('pages.common.disable')"
                @reload="() => query()"
              />
            </template>
            <template #action="{ row }">
              <Space>
                <CardActions :items="rowActions(row)" />
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <CardViewPanel
            v-else
            :columns="Number(cardColumns)"
            :filtered="filtersActive"
            :page-num="page.pageNum"
            :page-size="page.pageSize"
            :refreshing="refreshing"
            :rows="cardRows"
            :status="panelStatus"
            :total="cardTotal"
            @clear-filters="handleClearFilters"
            @retry="() => refresh()"
            @update:page-num="onPanelPageChange"
            @update:page-size="onPanelPageSizeChange"
          >
            <template #empty>
              <AiModelEmpty
                :filters-active="filtersActive"
                :total-count="totalCount"
                @preset="handleAddWithPreset"
              />
            </template>
            <template #default="{ record }">
              <AiModelCard
                :actions="rowActions(record)"
                :checked="isSelected(record)"
                :record="record"
                :status-api="(checked) => handleChangeStatus(checked, record)"
                :status-disabled="
                  !canEditModel || record.isDefault === YesNo.Yes
                "
                @reload="() => refresh()"
                @select="(checked) => setSelected(record, checked)"
              />
            </template>
          </CardViewPanel>
        </div>
      </div>
    </Spin>
    <AiModelDrawer @reload="() => refresh()" />
  </Page>
</template>
