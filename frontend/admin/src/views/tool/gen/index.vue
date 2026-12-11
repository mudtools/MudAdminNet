<script setup lang="ts">
import type { ID } from '@/api/common';
import type { Recordable } from '@/types';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, onMounted, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import {
  batchGenCode,
  generatedList,
  genRemove,
  getDataSourceNames,
  syncDb,
} from '@/api/tool/gen';
import { Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { downloadByData } from '@/utils/file/download';
import {
  CodeOutlined,
  DeleteOutlined,
  QuestionCircleOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin } from 'antdv-next';
import dayjs from 'dayjs';
import { VxeGrid } from 'vxe-table';

import codePreviewModal from './code-preview-modal.vue';
import { columns } from './data';
import GenSearchForm from './gen-search.vue';
import howToUseModal from './md/how-to-use-modal.vue';
import tableImportModal from './table-import-modal.vue';

const searchFormRef = ref<InstanceType<typeof GenSearchForm>>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

interface GenRow {
  tableId: ID;
  tableName?: string;
  [key: string]: any;
}

const dataSourceOptions = ref<{ label: string; value: string }[]>([]);

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<GenRow>({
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
          return await generatedList({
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
    keyField: 'tableId',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'tool-gen-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const tableRef = useTemplateRef<VxeGridInstance<GenRow>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<GenRow[]>([]);

onMounted(async () => {
  // 获取数据源
  const ret = await getDataSourceNames();
  const options = [{ label: t('pages.tool.gen.allDataSource'), value: '' }];
  const transOptions = ret.map((item) => ({ label: item, value: item }));
  options.push(...transOptions);
  dataSourceOptions.value = options;
});

const [CodePreviewModal, previewModalApi] = useVbenModal({
  connectedComponent: codePreviewModal,
});

function handlePreview(record: Recordable<any>) {
  previewModalApi.setData({ tableId: record.tableId });
  previewModalApi.open();
}

const router = useRouter();
function handleEdit(record: Recordable<any>) {
  router.push(`/tool/gen-edit/index/${record.tableId}`);
}

async function handleSync(record: Recordable<any>) {
  await syncDb(record.tableId);
  await query();
}

/**
 * 批量生成代码
 */
async function handleBatchGen() {
  const rows = getCheckedRows();
  const ids = rows.map((row: any) => row.tableId);
  if (ids.length === 0) {
    window.message.info(t('pages.tool.gen.selectTablesToGenerate'));
    return;
  }
  const hideLoading = window.message.loading(t('pages.common.downloadLoading'));
  try {
    const params = ids.join(',');
    const data = await batchGenCode(params);
    const timestamp = Date.now();
    downloadByData(
      data,
      `${t('pages.tool.gen.batchFileName')}_${timestamp}.zip`,
    );
  } finally {
    hideLoading();
  }
}

async function handleDownload(record: Recordable<any>) {
  const hideLoading = window.message.loading(t('pages.tool.gen.loading'));
  try {
    const blob = await batchGenCode(record.tableId);
    const filename = `${t('pages.tool.gen.codeFileName')}_${record.tableName}_${dayjs().valueOf()}.zip`;
    downloadByData(blob, filename);
  } catch (error) {
    console.error(error);
  } finally {
    hideLoading();
  }
}

/**
 * 删除
 * @param record
 */
async function handleDelete(record: Recordable<any>) {
  await genRemove(record.tableId);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(record, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: any) => row.tableId);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await genRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

const [TableImportModal, tableImportModalApi] = useVbenModal({
  connectedComponent: tableImportModal,
});

function handleImport() {
  tableImportModalApi.open();
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

const [HowToUseModal, howToUseModalApi] = useVbenModal({
  connectedComponent: howToUseModal,
});

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as GenRow[];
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
        <GenSearchForm
          ref="searchFormRef"
          :data-source-options="dataSourceOptions"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(QuestionCircleOutlined)"
                type="link"
                @click="howToUseModalApi.open()"
              >
                {{ $t('pages.tool.gen.howToUse') }}
              </a-button>
              <a-button
                :disabled="checkedRows.length === 0"
                v-access:code="['tool:gen:code']"
                :icon="h(CodeOutlined)"
                @click="handleBatchGen"
              >
                {{ $t('pages.common.generate') }}
              </a-button>
              <a-button
                type="primary"
                v-access:code="['tool:gen:import']"
                :icon="h(UploadOutlined)"
                @click="handleImport"
              >
                {{ $t('pages.common.import') }}
              </a-button>
              <a-button
                :disabled="checkedRows.length === 0"
                danger
                type="primary"
                v-access:code="['tool:gen:remove']"
                :icon="h(DeleteOutlined)"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </GenSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.tool.gen.title') }}
              </div>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  variant="link"
                  color="green"
                  v-access:code="['tool:gen:preview']"
                  @click.stop="handlePreview(row)"
                >
                  {{ $t('pages.common.preview') }}
                </action-button>
                <action-button
                  size="small"
                  type="link"
                  v-access:code="['tool:gen:edit']"
                  @click.stop="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <Popconfirm
                  :title="
                    $t('pages.tool.gen.confirmSync', { name: row.tableName })
                  "
                  placement="left"
                  @confirm="handleSync(row)"
                >
                  <action-button
                    size="small"
                    type="link"
                    v-access:code="['tool:gen:edit']"
                    @click.stop=""
                  >
                    {{ $t('pages.common.sync') }}
                  </action-button>
                </Popconfirm>
                <action-button
                  size="small"
                  type="link"
                  v-access:code="['tool:gen:code']"
                  @click.stop="handleDownload(row)"
                >
                  {{ $t('pages.common.generate') }}
                </action-button>
                <Popconfirm
                  :title="
                    $t('pages.tool.gen.confirmDelete', { name: row.tableName })
                  "
                  placement="left"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    danger
                    size="small"
                    type="link"
                    v-access:code="['tool:gen:remove']"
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
    <CodePreviewModal />
    <TableImportModal @reload="() => query()" />
    <HowToUseModal />
  </Page>
</template>
