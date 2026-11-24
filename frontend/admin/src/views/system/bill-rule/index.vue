<script setup lang="ts">
import type { SysBillRule } from '@/api/system/bill-rule/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  billRuleChangeStatus,
  billRuleExport,
  billRuleList,
  billRuleRemove,
} from '@/api/system/bill-rule';
import { Page, useVbenDrawer, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { useBlobExport } from '@/utils/file/export';
import {
  DeleteOutlined,
  DownloadOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import BillRuleSearchForm from './bill-rule-search.vue';
import { columns } from './data';
import ResetModal from './reset-modal.vue';
import ruleDrawer from './rule-drawer.vue';

const searchFormRef = ref<InstanceType<typeof BillRuleSearchForm>>();
const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<SysBillRule>({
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
          return await billRuleList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: {
    slots: { buttons: 'toolbar-left' },
  },
  id: 'system-bill-rule-index',
});

const tableRef = useTemplateRef<VxeGridInstance<SysBillRule>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<SysBillRule[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const [RuleDrawer, drawerApi] = useVbenDrawer({
  connectedComponent: ruleDrawer,
});

const [ResetSequenceModal, resetModalApi] = useVbenModal({
  connectedComponent: ResetModal,
});

const { hasAccessByCodes } = useAccess();

function handleAdd() {
  drawerApi.setData({});
  drawerApi.open();
}

function handleEdit(record: SysBillRule) {
  drawerApi.setData({ id: record.id });
  drawerApi.open();
}

async function handleChangeStatus(
  checked: SwitchProps['checked'],
  row: SysBillRule,
) {
  await billRuleChangeStatus(row.id!, checked ? '0' : '1', row.version);
}

/** 只有含流水段且不要求唯一的规则可以重置（与后端拒绝条件一致） */
function canReset(row: SysBillRule) {
  return (
    row.uniqueFlag !== 'Y' &&
    !!row.segments?.some((segment) => segment.kind === 'serial')
  );
}

function handleReset(row: SysBillRule) {
  resetModalApi.setData({
    id: row.id,
    ruleCode: row.ruleCode,
    ruleName: row.ruleName,
  });
  resetModalApi.open();
}

async function handleDelete(row: SysBillRule) {
  await billRuleRemove([row.id!]);
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const ids = getCheckedRows().map((row) => row.id!);
  window.modal.confirm({
    title: '提示',
    okType: 'danger',
    content: `确认删除选中的${ids.length}条规则吗？已发号或已被表单引用的规则会被拒绝。`,
    onOk: async () => {
      await billRuleRemove(ids);
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

const { exportBlob, exportLoading, buildExportFileName } =
  useBlobExport(billRuleExport);
async function handleExport() {
  const formValues = (await searchFormRef.value?.getValues()) ?? {};
  const fileName = buildExportFileName('单据规则');
  exportBlob({ data: formValues, fileName });
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as SysBillRule[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="300"
      :spinning="tableLoading"
      size="large"
    >
      <div class="flex h-full flex-col gap-3">
        <BillRuleSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['system:billRule:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                v-access:code="['system:billRule:export']"
                :disabled="exportLoading"
                :icon="h(DownloadOutlined)"
                :loading="exportLoading"
                @click="handleExport"
              >
                {{ $t('pages.common.export') }}
              </a-button>
              <a-button
                v-access:code="['system:billRule:remove']"
                danger
                :disabled="checkedRows.length === 0"
                :icon="h(DeleteOutlined)"
                type="primary"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </BillRuleSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">单据规则列表</div>
            </template>
            <template #status="{ row }">
              <ApiSwitch
                :api="(checked) => handleChangeStatus(checked, row)"
                checked-text="启用"
                :disabled="!hasAccessByCodes(['system:billRule:edit'])"
                :value="row.status === '0'"
                un-checked-text="停用"
                @reload="() => query()"
              />
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['system:billRule:edit']"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <action-button
                  v-access:code="['system:billRule:reset']"
                  :disabled="!canReset(row)"
                  @click="handleReset(row)"
                >
                  重置流水
                </action-button>
                <Popconfirm
                  placement="left"
                  title="确认删除？"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    v-access:code="['system:billRule:remove']"
                    danger
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </action-button>
                </Popconfirm>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>

    <RuleDrawer @reload="() => query()" />
    <ResetSequenceModal @reload="() => query()" />
  </Page>
</template>
