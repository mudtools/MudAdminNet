<script setup lang="ts">
import type {
  AiQuotaAssignmentVo,
  AiQuotaSubjectType,
} from '@mud/contracts/ai';
import type { MenuProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { Component } from 'vue';

import { computed, h, ref, useTemplateRef } from 'vue';

import { aiQuotaPage, aiQuotaRemove } from '@/api/ai/quota';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { getDictOptions } from '@/utils/dict';
import {
  AimOutlined,
  ApartmentOutlined,
  DeleteOutlined,
  GlobalOutlined,
  MoreOutlined,
  PlusOutlined,
  ReloadOutlined,
  SettingOutlined,
  SnippetsOutlined,
  TeamOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { dateCell, DictEnum } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Dropdown, Popconfirm, Segmented, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import QuotaAssignmentModal from './quota-assignment-modal.vue';
import QuotaBatchModal from './quota-batch-modal.vue';
import QuotaEffectiveModal from './quota-effective-modal.vue';
import QuotaPolicyModal from './quota-policy-modal.vue';
import QuotaSearch from './quota-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

/** 主体维度图标：字典值固定为 User / Dept / Role / Global，未命中时回退全局图标 */
const tabIcons: Record<string, Component> = {
  Dept: ApartmentOutlined,
  Global: GlobalOutlined,
  Role: TeamOutlined,
  User: UserOutlined,
};

/** 额度按主体维度分 Tab：用户直配 / 部门 / 角色 / 全局默认，取值统一取字典 */
const activeTab = ref<AiQuotaSubjectType>('User');
const tabOptions = computed(() =>
  getDictOptions(DictEnum.AI_QUOTA_SUBJECT_TYPE).map((option) => ({
    ...option,
    icon: h(tabIcons[String(option.value)] ?? GlobalOutlined),
  })),
);

const { hasAccessByCodes } = useAccess();

const searchFormRef = ref<InstanceType<typeof QuotaSearch>>();
const tableRef =
  useTemplateRef<VxeGridInstance<AiQuotaAssignmentVo>>('tableRef');
const tableLoading = ref(false);
const checkedRows = ref<AiQuotaAssignmentVo[]>([]);

const columns = [
  { type: 'checkbox' as const, width: 48 },
  {
    type: 'seq' as const,
    title: 'pages.common.serial',
    width: 60,
    align: 'center' as const,
  },
  {
    title: 'pages.ai-quota.columnSubject',
    field: 'subjectName',
    minWidth: 170,
    slots: { default: 'subject' },
    showOverflow: 'tooltip' as const,
  },
  {
    title: 'pages.ai-quota.columnPolicy',
    field: 'policyName',
    minWidth: 130,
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
    width: 140,
    fixed: 'right' as const,
    resizable: false,
    slots: { default: 'actions' },
  },
];

const gridOptions = withDefaultVxeGridOptions<AiQuotaAssignmentVo>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  rowConfig: { keyField: 'id' },
  id: 'ai-quota-index',
  rowClassName: ({ row }) => (row.subjectActive ? '' : 'opacity-60'),
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          return await aiQuotaPage({
            keyword: (values.keyword as string | undefined) ?? undefined,
            modelKey: (values.modelKey as string | undefined) ?? undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            policyId:
              (values.policyId as number | string | undefined) ?? undefined,
            subjectId:
              (values.subjectId as number | string | undefined) ?? undefined,
            subjectType: activeTab.value,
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
  activeTab.value = value as AiQuotaSubjectType;
  // 主体维度切换后原主体不再适用，先清空再查，避免拿用户 ID 去查部门
  searchFormRef.value?.clearTarget();
  checkedRows.value = [];
  void reload();
}

function handleSearchReset() {
  checkedRows.value = [];
  void reload();
}

function handleAdd() {
  assignmentModalApi.setData({ subjectType: activeTab.value });
  assignmentModalApi.open();
}

function handleEdit(row: AiQuotaAssignmentVo) {
  assignmentModalApi.setData({
    id: row.id,
    subjectType: row.subjectType as AiQuotaSubjectType,
  });
  assignmentModalApi.open();
}

async function handleDelete(rows: AiQuotaAssignmentVo[]) {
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
    content: t('pages.common.deleteSelected', { count: rows.length }),
    okType: 'danger',
    onOk: () => handleDelete(rows),
    title: t('pages.common.tip'),
  });
}

/** 清理当前列表中的失效主体（停用/已删除用户、部门、角色） */
function handleCleanupStale() {
  const stale = (tableRef.value?.getTableData().fullData ?? []).filter(
    (row) => !row.subjectActive,
  );
  if (stale.length === 0) {
    window.message?.info?.(t('pages.ai-quota.cleanupStaleEmpty'));
    return;
  }
  window.modal.confirm({
    content: t('pages.ai-quota.cleanupStaleConfirm', { count: stale.length }),
    okType: 'danger',
    onOk: () => handleDelete(stale),
    title: t('pages.ai-quota.cleanupStale'),
  });
}

/** “更多”下拉菜单动作 */
function handleMoreAction(key: string) {
  switch (key) {
    case 'cleanup': {
      handleCleanupStale();
      break;
    }
    case 'delete': {
      handleMultiDelete();
      break;
    }
    case 'effective': {
      effectiveModalApi.open();
      break;
    }
    case 'refresh': {
      void reload();
      break;
    }
  }
}

/** 低频次级操作统一收进“更多”下拉，批量绑定与策略管理保持主工具条可见 */
const moreMenuItems = computed<MenuProps['items']>(() => {
  const items: NonNullable<MenuProps['items']> = [];
  if (hasAccessByCodes(['ai:quota:list'])) {
    items.push({
      icon: h(AimOutlined),
      key: 'effective',
      label: t('pages.ai-quota.effectiveTitle'),
    });
  }
  if (hasAccessByCodes(['ai:quota:edit'])) {
    items.push({
      danger: true,
      disabled: checkedRows.value.length === 0,
      icon: h(DeleteOutlined),
      key: 'delete',
      label: t('pages.common.delete'),
    });
    items.push({
      disabled: activeTab.value === 'Global',
      key: 'cleanup',
      label: t('pages.ai-quota.cleanupStale'),
    });
  }
  items.push({
    icon: h(ReloadOutlined),
    key: 'refresh',
    label: t('pages.common.refresh'),
  });
  return items;
});

const [AssignmentModalComponent, assignmentModalApi] = useVbenModal({
  connectedComponent: QuotaAssignmentModal,
});
const [BatchModalComponent, batchModalApi] = useVbenModal({
  connectedComponent: QuotaBatchModal,
});
const [PolicyModalComponent, policyModalApi] = useVbenModal({
  connectedComponent: QuotaPolicyModal,
});
const [EffectiveModalComponent, effectiveModalApi] = useVbenModal({
  connectedComponent: QuotaEffectiveModal,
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
          allow-inactive
          :subject-type="activeTab"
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
                :icon="h(SnippetsOutlined)"
                @click="batchModalApi.open()"
              >
                {{ $t('pages.ai-quota.batchTitle') }}
              </Button>
              <Button
                v-access:code="['ai:quota:edit']"
                :icon="h(SettingOutlined)"
                @click="policyModalApi.open()"
              >
                {{ $t('pages.ai-quota.policyTitle') }}
              </Button>
              <Dropdown
                :menu="{
                  items: moreMenuItems,
                  onClick: (info) => handleMoreAction(info.key),
                }"
                :trigger="['click']"
              >
                <Button :icon="h(MoreOutlined)">
                  {{ $t('pages.common.more') }}
                </Button>
              </Dropdown>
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

            <template #subject="{ row }">
              <div class="flex flex-col gap-0.5">
                <span class="flex items-center gap-1">
                  <span>
                    {{
                      row.subjectType === 'Global'
                        ? $t('pages.ai-quota.globalDefault')
                        : row.subjectName || '-'
                    }}
                  </span>
                  <Tag v-if="!row.subjectActive" color="warning">
                    {{ $t('pages.ai-quota.subjectInactive') }}
                  </Tag>
                </span>
                <span
                  v-if="row.subjectType === 'User'"
                  class="text-muted-foreground text-xs"
                >
                  {{ row.subjectCode || '-' }}
                  <template v-if="row.subjectGroupName">
                    · {{ row.subjectGroupName }}
                  </template>
                </span>
                <span
                  v-else-if="row.coveredUserCount != null"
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
    <AssignmentModalComponent @reload="reload()" />
    <BatchModalComponent @reload="reload()" />
    <PolicyModalComponent @reload="reload()" />
    <EffectiveModalComponent @reload="reload()" />
  </Page>
</template>
