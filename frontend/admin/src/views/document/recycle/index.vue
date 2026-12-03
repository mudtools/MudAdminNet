<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentRecycleItem,
} from '@/api/document/model';
import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps,
} from 'vxe-table';

import { computed, onMounted, ref, useTemplateRef } from 'vue';

import {
  documentCategoryTree,
  documentRecycleDownload,
  documentRecycleList,
  documentRecyclePurge,
  documentRecycleRestore,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import OfficePreview from '@/components/office-preview/index.vue';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { downloadFileFromBlob } from '@/utils/download';
import {
  buildCategoryTree,
  categorySelectOptions,
  documentDownloadName,
  errorMessage,
  formatFileSize,
} from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';
import { Button, message, Modal, Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import RecycleSearch from './recycle-search.vue';

defineOptions({ name: 'DocumentRecycle' });

const { hasAccessByCodes } = useAccess();
const canRestore = hasAccessByCodes(['document:recycle:restore']);
const canPurge = hasAccessByCodes(['document:recycle:purge']);
const canPreview = hasAccessByCodes(['document:document:preview']);
const canDownload = hasAccessByCodes(['document:document:download']);

const searchFormRef = ref<InstanceType<typeof RecycleSearch>>();
const categories = ref<DocumentCategory[]>([]);
const tableLoading = ref(false);
const selectedKeys = ref<string[]>([]);
const previewDocument = ref<DocumentRecycleItem | null>(null);

const categoryOptions = computed(() => categorySelectOptions(categories.value));
const hasSelection = computed(() => selectedKeys.value.length > 0);

const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 45, align: 'center', resizable: false },
  {
    field: 'name',
    title: '文档名称',
    minWidth: 220,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'code', title: '业务编号', width: 150 },
  {
    field: 'fileSize',
    title: '大小',
    width: 100,
    slots: { default: 'fileSize' },
    resizable: false,
  },
  { field: 'categoryName', title: '分类', width: 130 },
  {
    field: 'ownerName',
    title: '创建人',
    width: 120,
    slots: { default: 'ownerName' },
  },
  {
    field: 'deletedByName',
    title: '删除人',
    width: 120,
    slots: { default: 'deletedByName' },
  },
  {
    field: 'deletedTime',
    title: '删除时间',
    width: 170,
    slots: { default: 'deletedTime' },
  },
  {
    field: 'action',
    title: '操作',
    width: 'auto',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
  },
];

const gridOptions = withDefaultVxeGridOptions<DocumentRecycleItem>({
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
        const keyword = String(values.keyword ?? '').trim();
        tableLoading.value = true;
        try {
          return await documentRecycleList({
            categoryId:
              values.categoryId && values.categoryId !== 'ALL'
                ? values.categoryId
                : undefined,
            keyword: keyword || undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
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
  id: 'document-recycle-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncSelectionFromGrid,
  checkboxChange: syncSelectionFromGrid,
};

const tableRef =
  useTemplateRef<VxeGridInstance<DocumentRecycleItem>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncSelectionFromGrid,
);

function getGridSelectedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as DocumentRecycleItem[];
}

function syncSelectionFromGrid() {
  selectedKeys.value = getGridSelectedRows().map((row) => String(row.id));
}

function clearSelection() {
  selectedKeys.value = [];
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
}

async function loadCategories() {
  try {
    categories.value = buildCategoryTree((await documentCategoryTree()) ?? []);
  } catch (caught) {
    message.error(errorMessage(caught, '分类加载失败'));
  }
}

function handleSearchSubmit(data: Record<string, any>) {
  clearSelection();
  reload(data);
}

function handleSearchReset() {
  clearSelection();
  reload();
}

async function handleDownload(record: DocumentRecycleItem) {
  try {
    const blob = await documentRecycleDownload(record.id);
    downloadFileFromBlob({
      fileName: documentDownloadName(record.name, record.fileSuffix),
      source: blob,
    });
  } catch (caught) {
    message.error(errorMessage(caught, '文档下载失败'));
  }
}

async function handleRestore(record: DocumentRecycleItem) {
  try {
    await documentRecycleRestore([record.id]);
    message.success('文档已恢复');
    tableRef.value?.setCheckboxRow(record, false);
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '文档恢复失败'));
  }
}

async function handlePurge(record: DocumentRecycleItem) {
  try {
    await documentRecyclePurge([record.id]);
    message.success('文档已彻底删除');
    tableRef.value?.setCheckboxRow(record, false);
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '文档彻底删除失败'));
  }
}

async function handleBatchRestore() {
  if (selectedKeys.value.length === 0) {
    return;
  }
  try {
    await documentRecycleRestore(selectedKeys.value);
    message.success(`已恢复 ${selectedKeys.value.length} 个文档`);
    clearSelection();
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '批量恢复失败'));
  }
}

async function handleBatchPurge() {
  if (selectedKeys.value.length === 0) {
    return;
  }
  try {
    await documentRecyclePurge(selectedKeys.value);
    message.success(`已彻底删除 ${selectedKeys.value.length} 个文档`);
    clearSelection();
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '批量彻底删除失败'));
  }
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(() => {
  void loadCategories();
});
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="300"
      size="large"
      :spinning="tableLoading"
    >
      <div class="flex h-full flex-col gap-3">
        <RecycleSearch
          ref="searchFormRef"
          :category-options="categoryOptions"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <Button
                :disabled="!hasSelection || !canRestore"
                @click="handleBatchRestore"
              >
                批量恢复
              </Button>
              <Popconfirm
                title="彻底删除后文档与 OSS 文件将被清理，且不可恢复。确认继续？"
                @confirm="handleBatchPurge"
              >
                <Button danger :disabled="!hasSelection || !canPurge">
                  批量彻底删除
                </Button>
              </Popconfirm>
            </Space>
          </template>
        </RecycleSearch>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">回收站列表</div>
            </template>
            <template #name="{ row }">
              <div class="font-medium">{{ row.name }}</div>
              <div class="text-muted-foreground text-xs">{{ row.code }}</div>
            </template>
            <template #fileSize="{ row }">
              {{ formatFileSize(row.fileSize) }}
            </template>
            <template #ownerName="{ row }">
              {{ row.ownerName || row.ownerId }}
            </template>
            <template #deletedByName="{ row }">
              {{ row.deletedByName || '-' }}
            </template>
            <template #deletedTime="{ row }">
              {{ formatTime(row.deletedTime) }}
            </template>
            <template #action="{ row }">
              <Space size="small">
                <Button
                  v-if="canPreview"
                  size="small"
                  type="link"
                  @click="previewDocument = row"
                >
                  预览
                </Button>
                <Button
                  v-if="canDownload"
                  size="small"
                  type="link"
                  @click="handleDownload(row)"
                >
                  下载
                </Button>
                <Button
                  v-if="canRestore"
                  size="small"
                  type="link"
                  @click="handleRestore(row)"
                >
                  恢复
                </Button>
                <Popconfirm
                  v-if="canPurge"
                  title="彻底删除后不可恢复，确认继续？"
                  @confirm="handlePurge(row)"
                >
                  <Button danger size="small" type="link">彻底删除</Button>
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

    <Modal
      :footer="null"
      :open="Boolean(previewDocument)"
      title="回收站文档预览"
      width="1080px"
      @cancel="previewDocument = null"
    >
      <OfficePreview
        v-if="previewDocument"
        :document-id="previewDocument.id"
        :file-name="
          documentDownloadName(previewDocument.name, previewDocument.fileSuffix)
        "
        :file-size="previewDocument.fileSize"
        :file-suffix="previewDocument.fileSuffix"
        recycled
      />
    </Modal>
  </Page>
</template>
