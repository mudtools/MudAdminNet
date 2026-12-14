<script setup lang="ts">
import type { OrgSyncSourceVo } from '@/api/org-sync/model';
import type { VxeGridInstance } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  orgSyncDryRun,
  orgSyncRun,
  orgSyncSourceList,
  orgSyncSourceProbe,
  orgSyncSourceRemove,
} from '@/api/org-sync';
import { Page, useVbenModal } from '@/components';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { Button, message, Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import runResultModal from './run-result-modal.vue';
import sourceModal from './source-modal.vue';

defineOptions({ name: 'OrgSyncSource' });

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<OrgSyncSourceVo>({
  checkboxConfig: {
    highlight: true,
    reserve: true,
  },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async () => {
        tableLoading.value = true;
        try {
          return await orgSyncSourceList();
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-org-sync-source-index',
});

const tableRef = useTemplateRef<VxeGridInstance<OrgSyncSourceVo>>('tableRef');
const { query } = useTableQuery(ref(), tableRef);
const checkedRows = ref<OrgSyncSourceVo[]>([]);

const gridEvents = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as OrgSyncSourceVo[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

const [SourceModal, modalApi] = useVbenModal({
  connectedComponent: sourceModal,
});

const [RunResultModal, runResultApi] = useVbenModal({
  connectedComponent: runResultModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

async function handleEdit(record: OrgSyncSourceVo) {
  modalApi.setData({ id: record.id });
  modalApi.open();
}

async function handleDelete(record: OrgSyncSourceVo) {
  try {
    await orgSyncSourceRemove([record.id]);
    message.success($t('pages.system.orgSync.deleteSuccess'));
    tableRef.value?.setCheckboxRow(record, false);
    await query();
  } catch (error) {
    message.error(String(error));
  }
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  if (rows.length === 0) {
    return;
  }
  window.modal.confirm({
    title: $t('pages.common.tip'),
    okType: 'danger',
    content: $t('pages.common.deleteSelected', { count: rows.length }),
    onOk: async () => {
      await orgSyncSourceRemove(rows.map((row) => row.id));
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

async function handleProbe(record: OrgSyncSourceVo) {
  try {
    await orgSyncSourceProbe(record.id);
    message.success($t('pages.system.orgSync.probeSuccess'));
  } catch (error) {
    message.error(String(error));
  }
}

async function handleDryRun(record: OrgSyncSourceVo) {
  const result = await orgSyncDryRun(record.id);
  runResultApi.setData({ result });
  runResultApi.open();
}

async function handleRun(record: OrgSyncSourceVo) {
  window.modal.confirm({
    title: $t('pages.system.orgSync.runConfirmTitle'),
    content: $t('pages.system.orgSync.runConfirmContent', {
      name: record.displayName,
    }),
    onOk: async () => {
      const result = await orgSyncRun(record.id);
      runResultApi.setData({ result });
      runResultApi.open();
      await query();
    },
  });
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
      <div class="bg-card flex h-full flex-col overflow-hidden rounded-lg">
        <VxeGrid ref="tableRef" v-bind="gridOptions" v-on="gridEvents">
          <template #toolbar-left>
            <div class="text-[16px] font-medium">
              {{ $t('pages.system.orgSync.list') }}
            </div>
            <Space class="ml-3">
              <Button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['system:orgSync:edit']"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </Button>
              <Button
                :disabled="checkedRows.length === 0"
                :icon="h(DeleteOutlined)"
                danger
                v-access:code="['system:orgSync:remove']"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </Button>
            </Space>
          </template>
          <template #action="{ row }">
            <Space>
              <Button
                size="small"
                v-access:code="['system:orgSync:edit']"
                @click="handleEdit(row)"
              >
                {{ $t('pages.common.edit') }}
              </Button>
              <Button
                size="small"
                v-access:code="['system:orgSync:edit']"
                @click="handleProbe(row)"
              >
                {{ $t('pages.system.orgSync.probe') }}
              </Button>
              <Button
                size="small"
                type="primary"
                ghost
                v-access:code="['system:orgSync:run']"
                @click="handleDryRun(row)"
              >
                {{ $t('pages.system.orgSync.dryRun') }}
              </Button>
              <Button
                size="small"
                type="primary"
                v-access:code="['system:orgSync:run']"
                @click="handleRun(row)"
              >
                {{ $t('pages.system.orgSync.execute') }}
              </Button>
              <Popconfirm
                placement="left"
                :title="$t('pages.common.deleteConfirm')"
                @confirm="handleDelete(row)"
              >
                <Button
                  danger
                  size="small"
                  v-access:code="['system:orgSync:remove']"
                  @click.stop=""
                >
                  {{ $t('pages.common.delete') }}
                </Button>
              </Popconfirm>
            </Space>
          </template>
        </VxeGrid>
      </div>
    </Spin>
    <SourceModal @reload="query" />
    <RunResultModal />
  </Page>
</template>
