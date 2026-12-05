<script setup lang="ts">
import type { Notice } from '@/api/system/notice/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  noticeExport,
  noticeExportPdf,
  noticeList,
  noticeRemove,
} from '@/api/system/notice';
import { ExportButton, Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { notificationMitt } from '@/utils/mitt/notification';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import noticeModal from './notice-modal.vue';
import NoticeSearchForm from './notice-search.vue';

const searchFormRef = ref<InstanceType<typeof NoticeSearchForm>>();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<Notice>({
  checkboxConfig: {
    // 高亮
    highlight: true,
    // 翻页时保留选中状态
    reserve: true,
    // 点击行选中
    // trigger: 'row',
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
          return await noticeList({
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
    keyField: 'noticeId',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-notice-index',
});

const tableRef = useTemplateRef<VxeGridInstance<Notice>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<Notice[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const [NoticeModal, modalApi] = useVbenModal({
  connectedComponent: noticeModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

async function handleEdit(record: Notice) {
  modalApi.setData({ id: record.noticeId });
  modalApi.open();
}

async function handleDelete(row: Notice) {
  await noticeRemove([row.noticeId]);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handlePreview(record: Notice) {
  notificationMitt.emit('openModal', record);
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: Notice) => row.noticeId);
  window.modal.confirm({
    title: $t('pages.common.tip'),
    okType: 'danger',
    content: $t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await noticeRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

async function buildExportParams() {
  return (await searchFormRef.value?.getValues()) ?? {};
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
  ] as Notice[];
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
        <NoticeSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['system:notice:add']"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <ExportButton
                :api="noticeExport"
                :file-name="$t('pages.system.notice.exportFileName')"
                :permission="['system:notice:export']"
                :params="buildExportParams"
              />
              <ExportButton
                :api="noticeExportPdf"
                extension="pdf"
                :file-name="$t('pages.system.notice.exportFileName')"
                :permission="['system:notice:export']"
                :params="buildExportParams"
                :text="$t('pages.common.exportPdf')"
              />
              <a-button
                :icon="h(DeleteOutlined)"
                :disabled="checkedRows.length === 0"
                danger
                type="primary"
                v-access:code="['system:notice:remove']"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </NoticeSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.system.notice.list') }}
              </div>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button @click="handlePreview(row)">
                  {{ $t('pages.common.info') }}
                </action-button>
                <action-button
                  v-access:code="['system:notice:edit']"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    danger
                    v-access:code="['system:notice:remove']"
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
    <NoticeModal @reload="() => query()" />
  </Page>
</template>
