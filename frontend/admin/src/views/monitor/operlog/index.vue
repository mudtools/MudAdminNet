<script setup lang="ts">
import type {
  OperationLog,
  OperationLogQuery,
} from '@/api/monitor/operlog/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import {
  operLogClean,
  operLogDelete,
  operLogExport,
  operLogList,
} from '@/api/monitor/operlog';
import { ExportButton, Page, useVbenDrawer } from '@/components';
import {
  addSortParams,
  resolveQueryFormValues,
  useTableQuery,
  useTableSelection,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { confirmDeleteModal } from '@/utils/modal';
import { ClearOutlined, DeleteOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import operationPreviewDrawer from './operation-preview-drawer.vue';
import OperlogSearchForm from './operlog-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const searchFormRef = ref<InstanceType<typeof OperlogSearchForm>>();

const tableLoading = ref(false);
const clearing = ref(false);
const batchDeleting = ref(false);

const gridOptions = withDefaultVxeGridOptions<OperationLog>({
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
          const params: OperationLogQuery = {
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          };
          // 添加排序参数
          addSortParams(params, sorts);
          return await operLogList(params);
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'operId',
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
    },
  },
  id: 'monitor-operlog-index',
});

const tableRef = useTemplateRef<VxeGridInstance<OperationLog>>('tableRef');

const { checkedRows, syncCheckedRows, clearSelection } = useTableSelection(
  () => tableRef.value,
  (row) => row.operId,
);

const { query, reload, refreshAfterRemove } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

const busy = computed(() => clearing.value || batchDeleting.value);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
  // 排序 重新请求接口
  sortChange: () => query(),
};

const [OperationPreviewDrawer, drawerApi] = useVbenDrawer({
  connectedComponent: operationPreviewDrawer,
});

/**
 * 预览
 * @param record 操作日志记录
 */
function handlePreview(record: OperationLog) {
  drawerApi.setData({ record });
  drawerApi.open();
}

/**
 * 单字符关键词后端会忽略，提示并按「未输入」处理以保持一致
 */
function normalizeKeyword(values: Record<string, any>, notify = false) {
  const result = { ...values };
  if (typeof result.keyword === 'string' && result.keyword.length === 1) {
    if (notify) {
      window.message.warning(t('pages.monitor.operlog.keywordMinLength'));
    }
    result.keyword = undefined;
  }
  return result;
}

/**
 * 清空全部日志
 */
function handleClear() {
  if (busy.value) {
    return;
  }
  confirmDeleteModal({
    confirmText: t('pages.common.clear'),
    warningText: t('pages.monitor.operlog.clearWarning'),
    onValidated: async () => {
      if (clearing.value) {
        return;
      }
      clearing.value = true;
      try {
        await operLogClean();
        clearSelection();
        await reload();
      } finally {
        clearing.value = false;
      }
    },
  });
}

/**
 * 删除日志
 */
function handleDelete() {
  if (busy.value || checkedRows.value.length === 0) {
    return;
  }
  const ids = checkedRows.value.map((row) => row.operId);
  if (ids.length === 0) {
    return;
  }
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      if (batchDeleting.value) {
        return;
      }
      batchDeleting.value = true;
      try {
        await operLogDelete(ids);
        clearSelection();
        await refreshAfterRemove();
      } finally {
        batchDeleting.value = false;
      }
    },
  });
}

async function buildExportParams() {
  const values = await resolveQueryFormValues(searchFormRef);
  return normalizeKeyword(values);
}

function handleSearchSubmit(data: Record<string, any>) {
  clearSelection();
  reload(normalizeKeyword(data, true));
}

function handleSearchReset() {
  clearSelection();
  reload();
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
        <OperlogSearchForm
          ref="searchFormRef"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <Button
                v-access:code="['monitor:operlog:remove']"
                :disabled="busy"
                :icon="h(ClearOutlined)"
                :loading="clearing"
                danger
                @click="handleClear"
              >
                {{ $t('pages.common.clear') }}
              </Button>
              <ExportButton
                :api="operLogExport"
                :file-name="$t('pages.monitor.operlog.exportName')"
                :permission="['monitor:operlog:export']"
                :params="buildExportParams"
              />
              <Button
                :disabled="checkedRows.length === 0 || busy"
                :icon="h(DeleteOutlined)"
                :loading="batchDeleting"
                danger
                v-access:code="['monitor:operlog:remove']"
                @click="handleDelete"
              >
                {{ $t('pages.common.delete') }}
              </Button>
            </Space>
          </template>
        </OperlogSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.monitor.operlog.list') }}
              </div>
            </template>
            <template #action="{ row }">
              <action-button
                v-access:code="['monitor:operlog:list']"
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
    <OperationPreviewDrawer />
  </Page>
</template>
