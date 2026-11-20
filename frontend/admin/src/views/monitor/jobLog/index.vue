<script setup lang="ts">
import type { PageQuery } from '@/api/common';
import type { JobLog } from '@/api/monitor/joblog/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { ref, useTemplateRef } from 'vue';

import { jobLogClean, jobLogDelete, jobLogList } from '@/api/monitor/joblog';
import { Page, useVbenDrawer } from '@/components';
import {
  addSortParams,
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { confirmDeleteModal } from '@/utils/modal';
import { Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import JoblogDetailDrawer from './joblog-detail-drawer.vue';
import JoblogSearchForm from './joblog-search.vue';

const searchFormRef = ref<InstanceType<typeof JoblogSearchForm>>();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<JobLog>({
  checkboxConfig: {
    // 高亮
    highlight: true,
    // 翻页时保留选中状态
    reserve: true,
    // 点击行选中
    trigger: 'row',
  },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page, sorts }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const params: PageQuery = {
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          };
          // 添加排序参数
          addSortParams(params, sorts);
          return await jobLogList(params);
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'jobLogId',
  },
  sortConfig: {
    // 远程排序
    remote: true,
    // 支持多字段排序 默认关闭
    multiple: true,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
  id: 'monitor-joblog-index',
});

const tableRef = useTemplateRef<VxeGridInstance<JobLog>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<JobLog[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
  // 排序 重新请求接口
  sortChange: () => query(),
};

const [JoblogDetailDrawerComp, drawerApi] = useVbenDrawer({
  connectedComponent: JoblogDetailDrawer,
});

/**
 * 详情
 * @param record 调度日志记录
 */
function handlePreview(record: JobLog) {
  drawerApi.setData({ record });
  drawerApi.open();
}

/**
 * 清空全部日志
 */
function handleClear() {
  confirmDeleteModal({
    onValidated: async () => {
      await jobLogClean();
      await reload();
    },
  });
}

/**
 * 删除日志
 */
async function handleDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: JobLog) => row.jobLogId);
  window.modal.confirm({
    title: '提示',
    okType: 'danger',
    content: `确认删除选中的${ids.length}条调度日志吗？`,
    onOk: async () => {
      await jobLogDelete(ids);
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
  ] as JobLog[];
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
      <div class="flex h-full flex-col gap-4">
        <JoblogSearchForm
          ref="searchFormRef"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        />
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="p-2 pt-0"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">调度日志列表</div>
            </template>
            <template #toolbar-right>
              <Space>
                <a-button
                  v-access:code="['monitor:jobLog:remove']"
                  @click="handleClear"
                >
                  {{ $t('pages.common.clear') }}
                </a-button>
                <a-button
                  :disabled="checkedRows.length === 0"
                  danger
                  type="primary"
                  v-access:code="['monitor:jobLog:remove']"
                  @click="handleDelete"
                >
                  {{ $t('pages.common.delete') }}
                </a-button>
              </Space>
            </template>
            <template #action="{ row }">
              <action-button
                v-access:code="['monitor:jobLog:list']"
                @click.stop="handlePreview(row)"
              >
                {{ $t('pages.common.preview') }}
              </action-button>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <JoblogDetailDrawerComp />
  </Page>
</template>
