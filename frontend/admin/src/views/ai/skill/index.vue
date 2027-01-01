<script setup lang="ts">
import type { AiSkill } from '@/api/ai/skill/model';
import type { ID } from '@/api/common';
import type { CardActionItem } from '@mud/ui/business/entity-card';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { SkillActionHandlers } from './skill-actions';

import { computed, h, nextTick, ref, useTemplateRef } from 'vue';

import { aiSkillList, aiSkillRemove, aiSkillSetStatus } from '@/api/ai/skill';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, UploadOutlined } from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { CardActions } from '@mud/ui/business/entity-card';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import {
  tablePagerDefaults,
  useDualViewList,
} from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import { Button, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiSkillCard from './ai-skill-card.vue';
import { columns } from './data';
import { filterSkills } from './helpers';
import { createSkillActions } from './skill-actions';
import SkillDetailDrawer from './skill-detail-drawer.vue';
import SkillEditModal from './skill-edit-modal.vue';
import SkillSearchForm from './skill-search.vue';
import SkillUploadModal from './skill-upload-modal.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof SkillSearchForm>>();
const tableRef = useTemplateRef<VxeGridInstance<AiSkill>>('tableRef');
const drawerRef =
  useTemplateRef<InstanceType<typeof SkillDetailDrawer>>('drawerRef');

const { hasAccessByCodes } = useAccess();
const canManageSkill = hasAccessByCodes(['ai:skill:manage']);

const tableLoading = ref(false);
const busyIds = ref<ID[]>([]);

const uploadOpen = ref(false);
const editOpen = ref(false);
const editSkill = ref<AiSkill | null>(null);
const drawerOpen = ref(false);
const drawerSkillId = ref<ID | null>(null);

function isBusy(id: ID) {
  return busyIds.value.includes(id);
}

function markBusy(id: ID, busy: boolean) {
  if (busy) {
    if (!busyIds.value.includes(id)) {
      busyIds.value = [...busyIds.value, id];
    }
    return;
  }
  busyIds.value = busyIds.value.filter((item) => item !== id);
}

function hasActiveFilters(values: Record<string, any>) {
  const params = values.params as
    undefined | { beginTime?: string; endTime?: string };
  return Boolean(
    String(values.keyword ?? '').trim() ||
    String(values.status ?? '').trim() ||
    params?.beginTime ||
    params?.endTime,
  );
}

const gridOptions = withDefaultVxeGridOptions<AiSkill>({
  checkboxConfig: { highlight: true, reserve: true },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: { ...tablePagerDefaults },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }) => {
        tableLoading.value = true;
        try {
          const resp = await getLocalPage({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
          });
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
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'ai-skill-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: (params: { records?: AiSkill[] }) => {
    const pageRows = (tableRef.value?.getData() ?? []) as AiSkill[];
    const checked = new Set(
      (params.records ?? []).map((row) => String(row.id)),
    );
    for (const row of pageRows) {
      toggleSelection(String(row.id), checked.has(String(row.id)));
    }
  },
  checkboxChange: (params: { checked?: boolean; row?: AiSkill }) => {
    if (params?.row) {
      toggleSelection(String(params.row.id), Boolean(params.checked));
    }
  },
};

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  () => void nextTick(syncCheckboxFromSelection),
);

/** 全量技能清单：接口缺省 pageSize 返回全部行，本地分页只拉取一次 */
async function loadAllSkills() {
  const result = await aiSkillList();
  return result.rows ?? [];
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
  handleSearchSubmit,
  handleSearchReset,
  handleCardPageChange,
  handleTablePageChange,
  setViewMode,
  toggleSelection,
  clearSelection,
  isSelected,
  getLocalPage,
} = useDualViewList<AiSkill>({
  listAll: loadAllSkills,
  localFilter: (rows, values) => filterSkills(rows, values),
  onError: () => window.message.error(t('pages.ai.skill.listLoadFailed')),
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
  status.value === 'idle' ? 'success' : status.value,
);
const filtersActive = computed(() => hasActiveFilters(currentValues.value));

/** 切回表格/翻页后，按共享选中态回填当前页勾选框 */
function syncCheckboxFromSelection() {
  const table = tableRef.value;
  if (!table) {
    return;
  }
  for (const row of (table.getData() ?? []) as AiSkill[]) {
    table.setCheckboxRow(row, isSelected(String(row.id)));
  }
}

function clearCheckedRows() {
  clearSelection();
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
}

async function onSearchSubmit(values: Record<string, any>) {
  clearCheckedRows();
  await handleSearchSubmit(values);
}

async function onSearchReset() {
  clearCheckedRows();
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

function handleDetail(record: AiSkill) {
  drawerSkillId.value = record.id;
  drawerOpen.value = true;
}

function handleEdit(record: AiSkill) {
  editSkill.value = record;
  editOpen.value = true;
}

function handleUploadOpen() {
  uploadOpen.value = true;
}

async function handleToggleStatus(record: AiSkill) {
  if (isBusy(record.id)) {
    return;
  }
  const nextStatus = record.status === '0' ? '1' : '0';
  markBusy(record.id, true);
  try {
    await aiSkillSetStatus({ ids: [record.id], status: nextStatus });
    window.message.success(
      t(
        nextStatus === '0'
          ? 'pages.ai.skill.toggleEnabled'
          : 'pages.ai.skill.toggleDisabled',
        {
          name: record.name,
        },
      ),
    );
    await refresh();
    if (drawerOpen.value && drawerSkillId.value === record.id) {
      await drawerRef.value?.reload();
    }
  } finally {
    markBusy(record.id, false);
  }
}

async function handleDelete(record: AiSkill) {
  await aiSkillRemove([record.id]);
  window.message.success(
    t('pages.ai.skill.deleteSkillSuccess', { name: record.name }),
  );
  toggleSelection(String(record.id), false);
  tableRef.value?.setCheckboxRow(record, false);
  if (drawerOpen.value && drawerSkillId.value === record.id) {
    drawerOpen.value = false;
    drawerSkillId.value = null;
  }
  await refresh();
}

function handleBatchStatus(statusValue: '0' | '1') {
  const ids = [...selectedKeys.value] as ID[];
  if (ids.length === 0) {
    return;
  }
  const statusLabel =
    statusValue === '0' ? t('pages.common.enable') : t('pages.common.disable');
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content: t('pages.ai.skill.batchStatusConfirm', {
      count: ids.length,
    }),
    okText: t('pages.common.confirm'),
    title: t('pages.ai.skill.batchStatusTitle', { status: statusLabel }),
    onOk: async () => {
      await aiSkillSetStatus({
        ids,
        status: statusValue,
      });
      window.message.success(
        t('pages.ai.skill.batchStatusDone', {
          count: ids.length,
          status: statusLabel,
        }),
      );
      clearCheckedRows();
      await refresh();
    },
  });
}

function handleBatchDelete() {
  const ids = [...selectedKeys.value] as ID[];
  if (ids.length === 0) {
    return;
  }
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content: t('pages.ai.skill.batchDeleteConfirm', { count: ids.length }),
    okText: t('pages.common.delete'),
    okType: 'danger',
    title: t('pages.ai.skill.batchDeleteTitle'),
    onOk: async () => {
      await aiSkillRemove(ids);
      window.message.success(
        t('pages.ai.skill.batchDeleteSuccess', { count: ids.length }),
      );
      clearCheckedRows();
      await refresh();
    },
  });
}

const skillActionHandlers: Omit<SkillActionHandlers, 'busy'> = {
  canManage: canManageSkill,
  onDelete: handleDelete,
  onDetail: handleDetail,
  onEdit: handleEdit,
  onToggleStatus: handleToggleStatus,
  t,
};

function rowActions(row: AiSkill): CardActionItem[] {
  return createSkillActions(row, {
    ...skillActionHandlers,
    busy: isBusy(row.id),
  });
}

async function handleUploaded() {
  await refresh();
}

async function handleEditSaved() {
  await refresh();
  if (drawerOpen.value && drawerSkillId.value) {
    await drawerRef.value?.reload();
  }
}

async function handleDrawerChanged() {
  await refresh();
}

function handleDrawerEdit(skill: AiSkill) {
  editSkill.value = skill;
  editOpen.value = true;
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :delay="300"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      size="large"
    >
      <div class="flex h-full flex-col gap-3">
        <SkillSearchForm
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
              <Button
                v-access:code="['ai:skill:manage']"
                :icon="h(UploadOutlined)"
                type="primary"
                @click="handleUploadOpen"
              >
                {{ $t('pages.ai.skill.upload') }}
              </Button>
              <template v-if="viewMode === 'table'">
                <span class="bg-border mx-1 h-5 w-px shrink-0" />
                <Button
                  v-access:code="['ai:skill:manage']"
                  :disabled="selectedKeys.length === 0"
                  @click="handleBatchStatus('0')"
                >
                  {{ $t('pages.ai.skill.batchEnable') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:manage']"
                  :disabled="selectedKeys.length === 0"
                  @click="handleBatchStatus('1')"
                >
                  {{ $t('pages.ai.skill.batchDisable') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:manage']"
                  :disabled="selectedKeys.length === 0"
                  :icon="h(DeleteOutlined)"
                  danger
                  @click="handleBatchDelete"
                >
                  {{ $t('pages.ai.skill.batchDelete') }}
                </Button>
              </template>
            </div>
          </template>
        </SkillSearchForm>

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
                {{ $t('pages.ai.skill.listTitle') }}
              </div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.skill.emptyHint') }}
              </div>
            </template>
            <template #status="{ row }">
              <Tag :color="row.status === '0' ? 'green' : 'default'">
                {{
                  row.status === '0'
                    ? $t('pages.ai.skill.statusEnabled')
                    : $t('pages.ai.skill.statusDisabled')
                }}
              </Tag>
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
            :empty-text="$t('pages.ai.skill.emptyHint')"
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
            <template #default="{ record }">
              <AiSkillCard
                :actions="rowActions(record)"
                :record="record"
                :selected="isSelected(String(record.id))"
              />
            </template>
          </CardViewPanel>
        </div>
      </div>
    </Spin>

    <SkillUploadModal v-model:open="uploadOpen" @uploaded="handleUploaded" />
    <SkillEditModal
      v-model:open="editOpen"
      :skill="editSkill"
      @saved="handleEditSaved"
    />
    <SkillDetailDrawer
      ref="drawerRef"
      v-model:open="drawerOpen"
      :skill-id="drawerSkillId"
      @changed="handleDrawerChanged"
      @edit="handleDrawerEdit"
    />
  </Page>
</template>
