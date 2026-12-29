<script setup lang="ts">
import type { FlowPrintTemplate } from '@/api/workflow/print/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  flowPrintTemplateList,
  flowPrintTemplateRemove,
} from '@/api/workflow/print';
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
import PrintModal from './print-modal.vue';
import PrintRenderModal from './print-render-modal.vue';
import PrintSearchForm from './print-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof PrintSearchForm>>();

/** 行内动作按权限码显隐（与后端 [RequirePermission] 一一对应） */
const { hasAccessByCodes } = useAccess();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<FlowPrintTemplate>({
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
          return await flowPrintTemplateList({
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
  id: 'workflow-print-index',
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

const tableRef = useTemplateRef<VxeGridInstance<FlowPrintTemplate>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<FlowPrintTemplate[]>([]);

const [PrintTemplateModal, modalApi] = useVbenModal({
  connectedComponent: PrintModal,
});
const [PrintRender, renderApi] = useVbenModal({
  connectedComponent: PrintRenderModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

async function handleEdit(record: FlowPrintTemplate) {
  modalApi.setData({ id: record.id });
  modalApi.open();
}

function handleRender(record: FlowPrintTemplate) {
  renderApi.setData({ template: record });
  renderApi.open();
}

async function handleDelete(row: FlowPrintTemplate) {
  try {
    await flowPrintTemplateRemove([row.id]);
    tableRef.value?.setCheckboxRow(row, false);
    await query();
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.print.deleteFailed'),
    );
  }
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: FlowPrintTemplate) => row.id);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      try {
        await flowPrintTemplateRemove(ids);
        tableRef.value?.clearCheckboxRow();
        tableRef.value?.clearCheckboxReserve();
        await query();
      } catch (error) {
        window.message.error(
          error instanceof Error
            ? error.message
            : t('pages.workflow.print.deleteFailed'),
        );
      }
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
  ] as FlowPrintTemplate[];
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
        <PrintSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['workflow:print:add']"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                :disabled="checkedRows.length === 0"
                :icon="h(DeleteOutlined)"
                danger
                type="primary"
                v-access:code="['workflow:print:remove']"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </PrintSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.workflow.print.listTitle') }}
              </div>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['workflow:print:render']"
                  @click.stop="handleRender(row)"
                >
                  {{ $t('pages.workflow.print.print') }}
                </action-button>
                <action-button
                  v-access:code="['workflow:print:edit']"
                  @click.stop="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <Popconfirm
                  v-if="hasAccessByCodes(['workflow:print:remove'])"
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
        <PrintTemplateModal @reload="() => query()" />
        <PrintRender />
      </div>
    </Spin>
  </Page>
</template>
