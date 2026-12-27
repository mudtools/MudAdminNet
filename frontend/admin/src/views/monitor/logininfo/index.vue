<script setup lang="ts">
import type { PageQuery } from '@/api/common';
import type { LoginLog } from '@/api/monitor/logininfo/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import {
  loginInfoClean,
  loginInfoExport,
  loginInfoList,
  loginInfoRemove,
  userUnlock,
} from '@/api/monitor/logininfo';
import { ExportButton, Page, useVbenModal } from '@/components';
import {
  addSortParams,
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
import { Button, Popconfirm, Space, Spin, Tooltip } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import loginInfoModal from './login-info-modal.vue';
import LogininfoSearchForm from './logininfo-search.vue';
import { useLoginInfoSelection } from './use-logininfo-selection';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof LogininfoSearchForm>>();
const tableLoading = ref(false);
const unlocking = ref(false);
const batchDeleting = ref(false);
const clearing = ref(false);
const removingId = ref<string>();

const tableRef = useTemplateRef<VxeGridInstance<LoginLog>>('tableRef');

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
      query: async ({ page, sorts }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const params: PageQuery = {
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          };
          addSortParams(params, sorts);
          return await loginInfoList(params);
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'infoId',
  },
  sortConfig: {
    remote: true,
    multiple: true,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'monitor-logininfo-index',
});

const { checkedRows, canUnlock, syncCheckedRows, clearSelection } =
  useLoginInfoSelection(() => tableRef.value);

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
  sortChange: () => query(),
};

const [LoginInfoModal, modalApi] = useVbenModal({
  connectedComponent: loginInfoModal,
});

const busy = computed(
  () =>
    unlocking.value ||
    batchDeleting.value ||
    clearing.value ||
    removingId.value !== undefined,
);

const unlockHint = computed(() =>
  canUnlock.value ? '' : t('pages.monitor.logininfo.unlockHint'),
);

function isRemoving(row: LoginLog) {
  return (
    removingId.value !== undefined && removingId.value === String(row.infoId)
  );
}

function handlePreview(record: LoginLog) {
  modalApi.setData(record);
  modalApi.open();
}

/** 删除后当前页为空且非第一页时回退上一页 */
async function refreshAfterRemove() {
  await query();
  const grid = tableRef.value;
  if (!grid) {
    return;
  }
  const currentPage = grid.getCurrentPage();
  const rows = grid.getTableData().fullData ?? [];
  if (currentPage > 1 && rows.length === 0) {
    await grid.setCurrentPage(currentPage - 1);
  }
}

function handleClear() {
  confirmDeleteModal({
    confirmText: t('pages.common.clear'),
    warningText: t('pages.monitor.logininfo.clearWarning'),
    onValidated: async () => {
      if (busy.value) {
        return;
      }
      clearing.value = true;
      try {
        await loginInfoClean();
        clearSelection();
        await reload();
      } finally {
        clearing.value = false;
      }
    },
  });
}

async function handleDelete(row: LoginLog) {
  if (busy.value) {
    return;
  }
  removingId.value = String(row.infoId);
  try {
    await loginInfoRemove([row.infoId]);
    clearSelection();
    await refreshAfterRemove();
  } finally {
    removingId.value = undefined;
  }
}

function handleMultiDelete() {
  if (busy.value || checkedRows.value.length === 0) {
    return;
  }
  const ids = checkedRows.value.map((row: LoginLog) => row.infoId);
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
        await loginInfoRemove(ids);
        clearSelection();
        await refreshAfterRemove();
      } finally {
        batchDeleting.value = false;
      }
    },
  });
}

function handleUnlock() {
  if (!canUnlock.value || busy.value) {
    return;
  }
  const record = checkedRows.value[0];
  const userName = record?.userName;
  if (!record || !userName) {
    return;
  }
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.monitor.logininfo.unlockConfirm', { userName }),
    onOk: async () => {
      if (unlocking.value) {
        return;
      }
      unlocking.value = true;
      try {
        await userUnlock(userName);
        clearSelection();
        await query();
      } finally {
        unlocking.value = false;
      }
    },
  });
}

async function buildExportParams() {
  return searchFormRef.value?.getValues() ?? {};
}

function handleSearchSubmit(data: Record<string, any>) {
  clearSelection();
  reload(data);
}

function handleSearchReset() {
  clearSelection();
  reload();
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
              <Button
                v-access:code="['monitor:logininfo:remove']"
                :disabled="busy"
                :icon="h(ClearOutlined)"
                :loading="clearing"
                danger
                @click="handleClear"
              >
                {{ $t('pages.common.clear') }}
              </Button>
              <ExportButton
                :api="loginInfoExport"
                :file-name="$t('pages.monitor.logininfo.exportFileName')"
                :permission="['monitor:logininfo:export']"
                :params="buildExportParams"
              />
              <Tooltip :title="unlockHint">
                <span class="inline-flex">
                  <Button
                    :disabled="!canUnlock || busy"
                    :icon="h(UnlockOutlined)"
                    :loading="unlocking"
                    v-access:code="['monitor:logininfo:unlock']"
                    @click="handleUnlock"
                  >
                    {{ $t('pages.common.unlock') }}
                  </Button>
                </span>
              </Tooltip>
              <Button
                :disabled="checkedRows.length === 0 || busy"
                :icon="h(DeleteOutlined)"
                :loading="batchDeleting"
                danger
                v-access:code="['monitor:logininfo:remove']"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </Button>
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
                    :disabled="busy"
                    :loading="isRemoving(row)"
                    v-access:code="['monitor:logininfo:remove']"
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
