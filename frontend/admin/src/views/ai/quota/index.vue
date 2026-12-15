<script setup lang="ts">
import type { AiQuotaTargetType, AiQuotaVo } from '@mud/contracts/ai';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import { aiQuotaPage, aiQuotaRemove } from '@/api/ai/quota';
import { Page, useVbenDrawer } from '@/components';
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
import { Button, Popconfirm, Segmented, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import QuotaDrawer from './quota-drawer.vue';
import QuotaSearch from './quota-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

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

const columns = [
  { type: 'checkbox' as const, width: 48 },
  {
    type: 'seq' as const,
    title: 'pages.common.serial',
    width: 60,
    align: 'center' as const,
  },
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
    formatter: dateCell,
  },
  {
    title: 'pages.common.action',
    field: 'action',
    width: 120,
    fixed: 'right' as const,
    resizable: false,
    slots: { default: 'actions' },
  },
];

const gridOptions = withDefaultVxeGridOptions<AiQuotaVo>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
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

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

function getCheckedRows() {
  return [...(tableRef.value?.getCheckboxRecords() ?? [])];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

function handleTabChange(value: number | string) {
  activeTab.value = value as AiQuotaTargetType;
  // 维度切换后原目标不再适用，先清空再查，避免拿用户 ID 去查部门
  searchFormRef.value?.clearTarget();
  checkedRows.value = [];
  void reload();
}

function handleSearchReset() {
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
  tableRef.value?.clearCheckboxRow();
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
          @submit="() => query()"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <Segmented
                class="shrink-0"
                :options="tabOptions"
                :value="activeTab"
                @change="handleTabChange"
              />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Button
                v-access:code="['ai:quota:edit']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </Button>
              <Button
                v-access:code="['ai:quota:edit']"
                danger
                :disabled="checkedRows.length === 0"
                :icon="h(DeleteOutlined)"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </Button>
              <Button :icon="h(ReloadOutlined)" @click="() => reload()">
                {{ $t('pages.common.refresh') }}
              </Button>
            </div>
          </template>
        </QuotaSearch>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai-quota.listTitle') }}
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
              <Tag v-if="!row.modelKey">
                {{ $t('pages.ai-quota.wildcardModel') }}
              </Tag>
              <span v-else>{{ row.modelKey }}</span>
            </template>

            <template #callLimit="{ row }">
              <Tag v-if="!row.dailyCallLimit">
                {{ $t('pages.ai-quota.unlimited') }}
              </Tag>
              <span v-else>{{ row.dailyCallLimit }}</span>
            </template>

            <template #tokenLimit="{ row }">
              <Tag v-if="!row.dailyTokenLimit">
                {{ $t('pages.ai-quota.unlimited') }}
              </Tag>
              <span v-else>{{ row.dailyTokenLimit }}</span>
            </template>

            <template #actions="{ row }">
              <div class="flex justify-center gap-1">
                <Button
                  v-access:code="['ai:quota:edit']"
                  size="small"
                  type="link"
                  @click.stop="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </Button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.ai-quota.removeConfirmContent')"
                  @confirm="handleDelete([row])"
                >
                  <Button
                    v-access:code="['ai:quota:edit']"
                    danger
                    size="small"
                    type="link"
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </Button>
                </Popconfirm>
              </div>
            </template>

            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai-quota.emptyHint') }}
              </div>
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <QuotaDrawerComponent @reload="reload()" />
  </Page>
</template>
