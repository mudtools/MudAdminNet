<script setup lang="ts">
import type { SysBillRule } from '@/api/system/bill-rule/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  billRuleChangeStatus,
  billRuleExport,
  billRuleExportPdf,
  billRuleList,
  billRuleRemove,
} from '@/api/system/bill-rule';
import { ExportButton, Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import BillRuleSearchForm from './bill-rule-search.vue';
import { columns } from './data';
import ResetModal from './reset-modal.vue';
import ruleModal from './rule-modal.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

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

const [RuleModal, modalApi] = useVbenModal({
  connectedComponent: ruleModal,
});

const [ResetSequenceModal, resetModalApi] = useVbenModal({
  connectedComponent: ResetModal,
});

const { hasAccessByCodes } = useAccess();

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

function handleEdit(record: SysBillRule) {
  modalApi.setData({ id: record.id });
  modalApi.open();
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
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.system.billRule.deleteSelectedConfirm', {
      count: ids.length,
    }),
    onOk: async () => {
      await billRuleRemove(ids);
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

async function buildExportParams() {
  return (await searchFormRef.value?.getValues()) ?? {};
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
              <ExportButton
                :api="billRuleExport"
                :file-name="t('pages.system.billRule.exportFileName')"
                :permission="['system:billRule:export']"
                :params="buildExportParams"
              />
              <ExportButton
                :api="billRuleExportPdf"
                extension="pdf"
                :file-name="t('pages.system.billRule.exportFileName')"
                :permission="['system:billRule:export']"
                :params="buildExportParams"
                :text="$t('pages.common.exportPdf')"
              />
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
              <div class="text-[16px] font-medium">
                {{ $t('pages.system.billRule.list') }}
              </div>
            </template>
            <template #status="{ row }">
              <ApiSwitch
                :api="(checked) => handleChangeStatus(checked, row)"
                :checked-text="$t('pages.common.enable')"
                :disabled="!hasAccessByCodes(['system:billRule:edit'])"
                :value="row.status === '0'"
                :un-checked-text="$t('pages.common.disable')"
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
                  {{ $t('pages.system.billRule.resetSerial') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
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

    <RuleModal @reload="() => query()" />
    <ResetSequenceModal @reload="() => query()" />
  </Page>
</template>
