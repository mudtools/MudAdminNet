<script setup lang="ts">
import type { Client } from '@/api/system/client/model';
import type { SearchField } from '@/components/table';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  clientChangeStatus,
  clientExport,
  clientList,
  clientRemove,
} from '@/api/system/client';
import { ExportButton, Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { DEFAULT_CLIENT_ID, DictEnum, EnableStatus } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import clientModal from './client-modal.vue';
import { columns } from './data';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const searchFormRef = ref<InstanceType<typeof SearchForm>>();
const searchFields: SearchField[] = [
  {
    label: 'pages.common.status',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_NORMAL_DISABLE,
  },
];

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<Client>({
  checkboxConfig: {
    // 高亮
    highlight: true,
    // 翻页时保留选中状态
    reserve: true,
    // 点击行选中
    // trigger: 'row',
    checkMethod: ({ row }) => (row as Client)?.clientId !== DEFAULT_CLIENT_ID,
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
          return await clientList({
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
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-client-index',
  showOverflow: false,
});

const tableRef = useTemplateRef<VxeGridInstance<Client>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<Client[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const [ClientModal, modalApi] = useVbenModal({
  connectedComponent: clientModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

async function handleEdit(record: Client) {
  modalApi.setData({ id: record.id });
  modalApi.open();
}

async function handleDelete(row: Client) {
  await clientRemove([row.id]);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: Client) => row.id);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await clientRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

async function buildExportParams() {
  return (await searchFormRef.value?.getValues()) ?? {};
}

const { hasAccessByCodes } = useAccess();
async function handleChangeStatus(
  checked: SwitchProps['checked'],
  row: Client,
) {
  await clientChangeStatus({
    clientId: row.clientId,
    status: checked ? EnableStatus.Enable : EnableStatus.Disable,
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
  ] as Client[];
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
        <SearchForm
          ref="searchFormRef"
          :fields="searchFields"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['system:client:add']"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <ExportButton
                :api="clientExport"
                :file-name="$t('pages.system.client.exportName')"
                :permission="['system:client:export']"
                :params="buildExportParams"
              />
              <a-button
                :icon="h(DeleteOutlined)"
                :disabled="checkedRows.length === 0"
                danger
                type="primary"
                v-access:code="['system:client:remove']"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </SearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.system.client.list') }}
              </div>
            </template>
            <template #status="{ row }">
              <!-- pc不允许禁用 禁用了直接登录不了 应该设置disabled -->
              <!-- 登录提示: 认证权限类型已禁用 -->
              <ApiSwitch
                :value="row.status === EnableStatus.Enable"
                :api="(checked) => handleChangeStatus(checked, row)"
                :disabled="
                  row.clientId === DEFAULT_CLIENT_ID ||
                  !hasAccessByCodes(['system:client:edit'])
                "
                @reload="() => query()"
              />
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['system:client:edit']"
                  @click.stop="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <Popconfirm
                  :disabled="row.clientId === DEFAULT_CLIENT_ID"
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    :disabled="row.clientId === DEFAULT_CLIENT_ID"
                    danger
                    v-access:code="['system:client:remove']"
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
    <ClientModal @reload="() => query()" />
  </Page>
</template>
