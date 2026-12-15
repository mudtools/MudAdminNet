<script setup lang="ts">
import type { AiSkill, AiSkillListQuery } from '@/api/ai/skill/model';
import type { ID } from '@/api/common';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import { aiSkillList, aiSkillRemove, aiSkillSetStatus } from '@/api/ai/skill';
import { Page } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, UploadOutlined } from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import { Button, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiSkillCard from './ai-skill-card.vue';
import { columns } from './data';
import { buildSkillListQuery } from './helpers';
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

const tableLoading = ref(false);
const checkedRows = ref<AiSkill[]>([]);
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

const gridOptions = withDefaultVxeGridOptions<AiSkill>({
  checkboxConfig: { highlight: true, reserve: true },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          return await aiSkillList(
            buildSkillListQuery(values, {
              pageNum: page.currentPage,
              pageSize: page.pageSize,
            }),
          );
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'ai-skill-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

/** 表格与卡片共用同一份查询构造：关键字统一映射 name，空值不下发 */
const {
  viewMode,
  cardRows,
  cardLoading,
  cardPage,
  totalPages,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  previousPage,
  nextPage,
} = useDualViewList<AiSkill>({
  buildQuery: (values, page) =>
    buildSkillListQuery(values as Record<string, any>, page),
  fetch: (params) => aiSkillList(params as AiSkillListQuery),
  onError: () => window.message.error(t('pages.ai.skill.listLoadFailed')),
  onViewChange: (mode) => {
    if (mode === 'card') {
      checkedRows.value = [];
    }
  },
  table: {
    refresh: () => query(),
    search: (values) => reload(values),
  },
});

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as AiSkill[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

function clearCheckedRows() {
  checkedRows.value = [];
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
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

function handleDelete(record: AiSkill) {
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content: t('pages.ai.skill.deleteContent', { name: record.name }),
    okText: t('pages.common.delete'),
    okType: 'danger',
    title: t('pages.ai.skill.deleteTitle'),
    onOk: async () => {
      await aiSkillRemove([record.id]);
      window.message.success(
        t('pages.ai.skill.deleteSkillSuccess', { name: record.name }),
      );
      tableRef.value?.setCheckboxRow(record, false);
      syncCheckedRows();
      if (drawerOpen.value && drawerSkillId.value === record.id) {
        drawerOpen.value = false;
        drawerSkillId.value = null;
      }
      await refresh();
    },
  });
}

function handleBatchStatus(status: '0' | '1') {
  const records = getCheckedRows();
  if (records.length === 0) {
    return;
  }
  const statusLabel =
    status === '0' ? t('pages.common.enable') : t('pages.common.disable');
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content: t('pages.ai.skill.batchStatusConfirm', {
      count: records.length,
    }),
    okText: t('pages.common.confirm'),
    title: t('pages.ai.skill.batchStatusTitle', { status: statusLabel }),
    onOk: async () => {
      await aiSkillSetStatus({
        ids: records.map((record) => record.id),
        status,
      });
      window.message.success(
        t('pages.ai.skill.batchStatusDone', {
          count: records.length,
          status: statusLabel,
        }),
      );
      clearCheckedRows();
      await refresh();
    },
  });
}

function handleBatchDelete() {
  const records = getCheckedRows();
  if (records.length === 0) {
    return;
  }
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content: t('pages.ai.skill.batchDeleteConfirm', { count: records.length }),
    okText: t('pages.common.delete'),
    okType: 'danger',
    title: t('pages.ai.skill.batchDeleteTitle'),
    onOk: async () => {
      await aiSkillRemove(records.map((record) => record.id));
      window.message.success(
        t('pages.ai.skill.batchDeleteSuccess', { count: records.length }),
      );
      clearCheckedRows();
      await refresh();
    },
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
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="300"
      size="large"
      :spinning="tableLoading"
    >
      <div class="flex h-full flex-col gap-3">
        <SkillSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <ViewModeSwitch v-model="viewMode" />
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
                  :disabled="checkedRows.length === 0"
                  @click="handleBatchStatus('0')"
                >
                  {{ $t('pages.ai.skill.batchEnable') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:manage']"
                  :disabled="checkedRows.length === 0"
                  @click="handleBatchStatus('1')"
                >
                  {{ $t('pages.ai.skill.batchDisable') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:manage']"
                  :disabled="checkedRows.length === 0"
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
                <action-button @click="handleDetail(row)">
                  {{ $t('pages.common.info') }}
                </action-button>
                <action-button
                  v-access:code="['ai:skill:manage']"
                  :disabled="isBusy(row.id)"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.ai.skill.actionEdit') }}
                </action-button>
                <action-button
                  v-access:code="['ai:skill:manage']"
                  :disabled="isBusy(row.id)"
                  :loading="isBusy(row.id)"
                  @click="handleToggleStatus(row)"
                >
                  {{
                    row.status === '0'
                      ? $t('pages.common.disable')
                      : $t('pages.common.enable')
                  }}
                </action-button>
                <action-button
                  v-access:code="['ai:skill:manage']"
                  danger
                  :disabled="isBusy(row.id)"
                  @click="handleDelete(row)"
                >
                  {{ $t('pages.common.delete') }}
                </action-button>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <CardViewPanel
            v-else
            :empty-text="$t('pages.ai.skill.emptyHint')"
            :loading="cardLoading"
            :page-num="cardPage.pageNum"
            :rows="cardRows"
            :total-pages="totalPages"
            @next="nextPage"
            @prev="previousPage"
          >
            <template #default="{ record }">
              <AiSkillCard
                :busy="isBusy(record.id)"
                :record="record"
                @detail="handleDetail"
                @edit="handleEdit"
                @remove="handleDelete"
                @toggle-status="handleToggleStatus"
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
