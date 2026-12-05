<script setup lang="ts">
import type { LoginLog } from '@/api/monitor/logininfo/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  loginInfoClean,
  loginInfoExport,
  loginInfoList,
  loginInfoRemove,
  userUnlock,
} from '@/api/monitor/logininfo';
import { ExportButton, Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { confirmDeleteModal } from '@/utils/modal';
import {
  ClearOutlined,
  DeleteOutlined,
  UnlockOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import loginInfoModal from './login-info-modal.vue';
import LogininfoSearchForm from './logininfo-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof LogininfoSearchForm>>();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<LoginLog>({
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
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          return await loginInfoList({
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
    keyField: 'infoId',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'monitor-logininfo-index',
});

const canUnlock = ref(false);
const tableRef = useTemplateRef<VxeGridInstance<LoginLog>>('tableRef');
const checkedRows = ref<LoginLog[]>([]);

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: (e) => {
    syncCheckedRows();
    const records = e.$grid?.getCheckboxRecords?.() ?? [];
    canUnlock.value = records.length === 1 && records[0]!.status === '1';
  },
};

const [LoginInfoModal, modalApi] = useVbenModal({
  connectedComponent: loginInfoModal,
});

function handlePreview(record: LoginLog) {
  modalApi.setData(record);
  modalApi.open();
}

function handleClear() {
  confirmDeleteModal({
    onValidated: async () => {
      await loginInfoClean();
      await reload();
    },
  });
}

async function handleDelete(row: LoginLog) {
  await loginInfoRemove([row.infoId]);
  // 取消该行选中状态，避免 reserve 记录残留导致顶部按钮状态错误
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: LoginLog) => row.infoId);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await loginInfoRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

async function handleUnlock() {
  const records = getCheckedRows();
  if (records.length !== 1) {
    return;
  }
  const { userName } = records[0]!;
  await userUnlock(userName);
  await query();
  canUnlock.value = false;
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
  syncCheckedRows();
}

async function buildExportParams() {
  return searchFormRef.value?.getValues() ?? {};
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
  ] as LoginLog[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}
</script>

<template>
  <Page auto-content-height>
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="tableLoading"
      size="large"
      :delay="300"
    >
      <div class="flex h-full flex-col gap-3">
        <LogininfoSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['monitor:logininfor:remove']"
                :icon="h(ClearOutlined)"
                @click="handleClear"
              >
                {{ $t('pages.common.clear') }}
              </a-button>
              <ExportButton
                :api="loginInfoExport"
                :file-name="$t('pages.monitor.logininfo.exportFileName')"
                :permission="['monitor:logininfor:export']"
                :params="buildExportParams"
              />
              <a-button
                :disabled="!canUnlock"
                color="green"
                variant="solid"
                type="primary"
                v-access:code="['monitor:logininfor:unlock']"
                :icon="h(UnlockOutlined)"
                @click="handleUnlock"
              >
                {{ $t('pages.common.unlock') }}
              </a-button>
              <a-button
                :disabled="checkedRows.length === 0"
                danger
                type="primary"
                v-access:code="['monitor:logininfor:remove']"
                :icon="h(DeleteOutlined)"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </LogininfoSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.monitor.logininfo.list') }}
              </div>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button @click.stop="handlePreview(row)">
                  {{ $t('pages.common.info') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="() => handleDelete(row)"
                >
                  <action-button
                    danger
                    v-access:code="['monitor:logininfor:remove']"
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </action-button>
                </Popconfirm>
              </Space>
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <LoginInfoModal />
  </Page>
</template>
