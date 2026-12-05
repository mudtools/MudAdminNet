<script setup lang="ts">
import type { OssConfig } from '@/api/system/oss-config/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  ossConfigChangeStatus,
  ossConfigList,
  ossConfigRemove,
} from '@/api/system/oss-config';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  DeleteOutlined,
  PlusOutlined,
  SettingOutlined,
} from '@antdv-next/icons';
import { YesNo } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import ossConfigImportModal from './oss-config-import-modal.vue';
import ossConfigModal from './oss-config-modal.vue';
import OssConfigSearchForm from './oss-config-search.vue';

const searchFormRef = ref<InstanceType<typeof OssConfigSearchForm>>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<OssConfig>({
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
          return await ossConfigList({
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
    keyField: 'ossConfigId',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-oss-config-index',
});

const tableRef = useTemplateRef<VxeGridInstance<OssConfig>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<OssConfig[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const [OssConfigModal, modalApi] = useVbenModal({
  connectedComponent: ossConfigModal,
});

const [OssConfigImportModal, importModalApi] = useVbenModal({
  connectedComponent: ossConfigImportModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

function handleImport() {
  importModalApi.open();
}

function handleImported(record: Partial<OssConfig>) {
  modalApi.setData({ record });
  modalApi.open();
}

async function handleEdit(record: OssConfig) {
  modalApi.setData({ id: record.ossConfigId });
  modalApi.open();
}

async function handleDelete(row: OssConfig) {
  await ossConfigRemove([row.ossConfigId]);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: OssConfig) => row.ossConfigId);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await ossConfigRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

const { hasAccessByCodes } = useAccess();
async function handleChangeStatus(
  checked: SwitchProps['checked'],
  row: OssConfig,
) {
  await ossConfigChangeStatus({
    ossConfigId: row.ossConfigId,
    configKey: row.configKey,
    status: checked ? YesNo.Yes : YesNo.No,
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
  ] as OssConfig[];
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
        <OssConfigSearchForm
          ref="searchFormRef"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['system:ossConfig:add']"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                color="green"
                variant="solid"
                :icon="h(SettingOutlined)"
                v-access:code="['system:ossConfig:add']"
                @click="handleImport"
              >
                {{ $t('pages.system.ossConfig.importConfig') }}
              </a-button>
              <a-button
                :icon="h(DeleteOutlined)"
                :disabled="checkedRows.length === 0"
                danger
                type="primary"
                v-access:code="['system:ossConfig:remove']"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </OssConfigSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.system.ossConfig.list') }}
              </div>
            </template>
            <template #status="{ row }">
              <ApiSwitch
                :value="row.status === YesNo.Yes"
                :api="(checked) => handleChangeStatus(checked, row)"
                :disabled="!hasAccessByCodes(['system:ossConfig:edit'])"
                :checked-text="$t('common.yes')"
                :un-checked-text="$t('common.no')"
                @reload="() => query()"
              />
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['system:ossConfig:edit']"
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
                    v-access:code="['system:ossConfig:remove']"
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
    <OssConfigModal @reload="() => query()" />
    <OssConfigImportModal @import="handleImported" />
  </Page>
</template>
