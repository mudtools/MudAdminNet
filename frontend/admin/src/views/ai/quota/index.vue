<script setup lang="ts">
import type { AiQuotaTargetType, AiQuotaVo } from '@mud/contracts/ai';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import { aiQuotaPage, aiQuotaRemove } from '@/api/ai/quota';
import { Page, useVbenDrawer } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  DeleteOutlined,
  PlusOutlined,
  ReloadOutlined,
} from '@antdv-next/icons';
import { dateCell } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Popconfirm, Segmented, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import QuotaDrawer from './quota-drawer.vue';
import QuotaSearch from './quota-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const { hasAccessByCodes } = useAccess();

/** 额度按目标维度分Tab：用户级 / 部门级 */
const activeTab = ref<AiQuotaTargetType>('User');
const tabOptions = computed(() => [
  { label: t('pages.ai-quota.tabUser'), value: 'User' },
  { label: t('pages.ai-quota.tabDept'), value: 'Dept' },
]);

const searchFormRef = ref<InstanceType<typeof QuotaSearch>>();
const tableRef = useTemplateRef<VxeGridInstance<AiQuotaVo>>('tableRef');
const tableLoading = ref(false);
const checkedRows = ref<AiQuotaVo[]>([]);

const canEdit = computed(() => hasAccessByCodes(['ai:quota:edit']));

const columns = computed(() => [
  { type: 'checkbox' as const, width: 48 },
  {
    title: 'pages.ai-quota.columnTarget',
    field: 'targetName',
    minWidth: 140,
    slots: { default: 'target' },
    showOverflow: 'tooltip' as const,
  },
  {
    title: 'pages.ai-quota.columnModel',
    field: 'modelKey',
    minWidth: 150,
    slots: { default: 'model' },
    showOverflow: 'tooltip' as const,
  },
  {
    title: 'pages.ai-quota.columnCallLimit',
    field: 'dailyCallLimit',
    width: 110,
    slots: { default: 'callLimit' },
  },
  {
    title: 'pages.ai-quota.columnTokenLimit',
    field: 'dailyTokenLimit',
    width: 130,
    slots: { default: 'tokenLimit' },
  },
  {
    title: 'pages.ai-quota.columnRemark',
    field: 'remark',
    minWidth: 140,
    showOverflow: 'tooltip' as const,
  },
  {
    title: 'pages.ai-quota.columnUpdateTime',
    field: 'updateTime',
    width: 170,
    slots: { default: 'updateTime' },
  },
  {
    title: 'pages.common.action',
    width: 120,
    fixed: 'right' as const,
    slots: { default: 'actions' },
  },
]);

const gridOptions = withDefaultVxeGridOptions<AiQuotaVo>({
  columns: columns.value,
  rowConfig: { keyField: 'id' },
  id: 'ai-quota-index',
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          return await aiQuotaPage({
            keyword: (values.keyword as string | undefined) ?? undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            targetId:
              (values.targetId as number | string | undefined) ?? undefined,
            targetType: activeTab.value,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  toolbarConfig: { slots: { buttons: 'toolbar-left', tools: 'toolbar-right' } },
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const { reload, reset } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

function handleSearchReset() {
  checkedRows.value = [];
  void reset();
}

function getCheckedRows() {
  return [...(tableRef.value?.getCheckboxRecords() ?? [])];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

function handleTabChange(value: number | string) {
  activeTab.value = value as AiQuotaTargetType;
  checkedRows.value = [];
  void reload();
}

function handleAdd() {
  drawerApi.setData({ targetType: activeTab.value });
  drawerApi.open();
}

function handleEdit(row: AiQuotaVo) {
  drawerApi.setData({ id: row.id, targetType: activeTab.value });
  drawerApi.open();
}

async function handleDelete(rows: AiQuotaVo[]) {
  if (rows.length === 0) {
    return;
  }
  await aiQuotaRemove(rows.map((row) => row.id));
  checkedRows.value = [];
  await reload();
}

function handleMultiDelete() {
  const rows = checkedRows.value;
  if (rows.length === 0) {
    return;
  }
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: rows.length }),
    onOk: () => handleDelete(rows),
  });
}

const [QuotaDrawerComponent, drawerApi] = useVbenDrawer({
  connectedComponent: QuotaDrawer,
});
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
        <QuotaSearch
          ref="searchFormRef"
          :target-type="activeTab"
          @reset="handleSearchReset"
          @submit="reload()"
        />
        <Segmented
          :options="tabOptions"
          :value="activeTab"
          @change="handleTabChange"
        />

        <VxeGrid
          ref="tableRef"
          v-bind="gridOptions"
          v-on="gridEvents"
          class="pt-0 pb-2"
        >
          <template #toolbar-left>
            <div class="flex items-center gap-2">
              <span class="text-[16px] font-medium">{{
                t('pages.ai-quota.listTitle')
              }}</span>
              <Button
                v-access:code="['ai:quota:edit']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </Button>
              <Popconfirm
                :disabled="!canEdit || checkedRows.length === 0"
                :title="$t('pages.ai-quota.removeConfirmContent')"
                @confirm="handleMultiDelete"
              >
                <Button
                  v-access:code="['ai:quota:edit']"
                  :disabled="checkedRows.length === 0"
                  :icon="h(DeleteOutlined)"
                  danger
                >
                  {{ $t('pages.common.delete') }}
                </Button>
              </Popconfirm>
              <Button :icon="h(ReloadOutlined)" @click="reload()">
                {{ $t('pages.common.refresh') }}
              </Button>
            </div>
          </template>

          <template #target="{ row }">
            <div class="flex flex-col gap-0.5">
              <span>{{ row.targetName || '-' }}</span>
              <span
                v-if="activeTab === 'User'"
                class="text-muted-foreground text-xs"
              >
                {{ row.targetCode || '-' }}
                <template v-if="row.targetDeptName">
                  · {{ row.targetDeptName }}
                </template>
              </span>
              <span
                v-else-if="row.coveredUserCount"
                class="text-muted-foreground text-xs"
              >
                {{
                  $t('pages.ai-quota.coveredUsers', {
                    count: row.coveredUserCount,
                  })
                }}
              </span>
            </div>
          </template>

          <template #model="{ row }">
            <Tag v-if="!row.modelKey">{{
              $t('pages.ai-quota.wildcardModel')
            }}</Tag>
            <span v-else>{{ row.modelKey }}</span>
          </template>

          <template #callLimit="{ row }">
            <Tag v-if="!row.dailyCallLimit">{{
              $t('pages.ai-quota.unlimited')
            }}</Tag>
            <span v-else>{{ row.dailyCallLimit }}</span>
          </template>

          <template #tokenLimit="{ row }">
            <Tag v-if="!row.dailyTokenLimit">{{
              $t('pages.ai-quota.unlimited')
            }}</Tag>
            <span v-else>{{ row.dailyTokenLimit }}</span>
          </template>

          <template #updateTime="{ row }">
            {{ dateCell(row.updateTime) }}
          </template>

          <template #actions="{ row }">
            <Space :size="4">
              <a
                v-access:code="['ai:quota:edit']"
                class="text-primary cursor-pointer"
                @click="handleEdit(row)"
              >
                {{ $t('pages.common.edit') }}
              </a>
              <Popconfirm
                :title="$t('pages.ai-quota.removeConfirmContent')"
                @confirm="handleDelete([row])"
              >
                <a
                  v-access:code="['ai:quota:edit']"
                  class="text-destructive cursor-pointer"
                >
                  {{ $t('pages.common.delete') }}
                </a>
              </Popconfirm>
            </Space>
          </template>
        </VxeGrid>
      </div>
    </Spin>
    <QuotaDrawerComponent @reload="reload()" />
  </Page>
</template>
