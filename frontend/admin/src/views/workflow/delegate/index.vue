<script setup lang="ts">
import type { FlowDelegate } from '@/api/workflow/delegate/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import { flowDelegateDelete, flowDelegateList } from '@/api/workflow/delegate';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import delegateModal from './delegate-modal.vue';
import DelegateSearchForm from './delegate-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof DelegateSearchForm>>();

/** 行内动作按权限码显隐（与后端 [RequirePermission] 一一对应） */
const { hasAccessByCodes } = useAccess();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<FlowDelegate>({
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
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          return await flowDelegateList({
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
  rowConfig: {
    keyField: 'id',
  },
  id: 'workflow-delegate-index',
  showOverflow: false,
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const tableRef = useTemplateRef<VxeGridInstance<FlowDelegate>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<FlowDelegate[]>([]);

const [DelegateModal, modalApi] = useVbenModal({
  connectedComponent: delegateModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

async function handleEdit(record: FlowDelegate) {
  modalApi.setData({ id: record.id });
  modalApi.open();
}

async function handleDelete(row: FlowDelegate) {
  await flowDelegateDelete([row.id]);
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: FlowDelegate) => row.id);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await flowDelegateDelete(ids);
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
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
  ] as FlowDelegate[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="tableLoading"
      size="large"
      :delay="300"
    >
      <div class="flex h-full flex-col gap-3">
        <DelegateSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['workflow:delegate:add']"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                :disabled="checkedRows.length === 0"
                :icon="h(DeleteOutlined)"
                danger
                type="primary"
                v-access:code="['workflow:delegate:remove']"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </DelegateSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.workflow.delegate.listTitle') }}
              </div>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['workflow:delegate:edit']"
                  @click.stop="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <Popconfirm
                  v-if="hasAccessByCodes(['workflow:delegate:remove'])"
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button danger @click.stop="">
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
        <DelegateModal @reload="() => query()" />
      </div>
    </Spin>
  </Page>
</template>
