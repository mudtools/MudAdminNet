<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentRecycleItem,
} from '@/api/document/model';

import { computed, onMounted, reactive, ref } from 'vue';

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
import { downloadFileFromBlob } from '@/utils/download';
import {
  buildCategoryTree,
  categorySelectOptions,
  documentDownloadName,
  errorMessage,
  formatFileSize,
} from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  Empty,
  Input,
  message,
  Modal,
  Popconfirm,
  Space,
  Spin,
  Table,
  TreeSelect,
} from 'antdv-next';

defineOptions({ name: 'DocumentRecycle' });

const { hasAccessByCodes } = useAccess();
const canRestore = hasAccessByCodes(['document:recycle:restore']);
const canPurge = hasAccessByCodes(['document:recycle:purge']);
const canPreview = hasAccessByCodes(['document:document:preview']);
const canDownload = hasAccessByCodes(['document:document:download']);

const rows = ref<DocumentRecycleItem[]>([]);
const categories = ref<DocumentCategory[]>([]);
const loading = ref(false);
const error = ref('');
const selectedKeys = ref<string[]>([]);
const previewDocument = ref<DocumentRecycleItem | null>(null);
const filters = reactive({ categoryId: 'ALL', keyword: '' });
const page = reactive({ pageNum: 1, pageSize: 20, total: 0 });

const columns = [
  { title: '文档名称', dataIndex: 'name', key: 'name', minWidth: 220 },
  { title: '业务编号', dataIndex: 'code', key: 'code', width: 150 },
  { title: '大小', dataIndex: 'fileSize', key: 'fileSize', width: 100 },
  { title: '分类', dataIndex: 'categoryName', key: 'categoryName', width: 130 },
  { title: '创建人', dataIndex: 'ownerName', key: 'ownerName', width: 120 },
  {
    title: '删除人',
    dataIndex: 'deletedByName',
    key: 'deletedByName',
    width: 120,
  },
  {
    title: '删除时间',
    dataIndex: 'deletedTime',
    key: 'deletedTime',
    width: 170,
  },
  { title: '操作', key: 'action', width: 240 },
];

const hasSelection = computed(() => selectedKeys.value.length > 0);

async function loadCategories() {
  try {
    categories.value = buildCategoryTree((await documentCategoryTree()) ?? []);
  } catch (caught) {
    error.value = errorMessage(caught, '分类加载失败');
  }
}

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const result = await documentRecycleList({
      categoryId: filters.categoryId === 'ALL' ? undefined : filters.categoryId,
      keyword: filters.keyword.trim() || undefined,
      pageNum: page.pageNum,
      pageSize: page.pageSize,
    });
    rows.value = result?.rows ?? [];
    page.total = Number(result?.total ?? 0);
    const validKeys = new Set(rows.value.map((row) => String(row.id)));
    selectedKeys.value = selectedKeys.value.filter((key) => validKeys.has(key));
    if (rows.value.length === 0 && page.pageNum > 1) {
      page.pageNum -= 1;
      await load();
    }
  } catch (caught) {
    error.value = errorMessage(caught, '回收站列表加载失败');
  } finally {
    loading.value = false;
  }
}

function handleSearch() {
  page.pageNum = 1;
  selectedKeys.value = [];
  void load();
}

function handleReset() {
  filters.categoryId = 'ALL';
  filters.keyword = '';
  handleSearch();
}

function handleSelectionChange(keys: (number | string)[]) {
  selectedKeys.value = [...new Set(keys.map(String))];
}

function handleTableChange(pagination: {
  current?: number;
  pageSize?: number;
}) {
  page.pageNum = pagination.current ?? 1;
  page.pageSize = pagination.pageSize ?? 20;
  selectedKeys.value = [];
  void load();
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
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '文档恢复失败'));
  }
}

async function handlePurge(record: DocumentRecycleItem) {
  try {
    await documentRecyclePurge([record.id]);
    message.success('文档已彻底删除');
    await load();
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
    selectedKeys.value = [];
    await load();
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
    selectedKeys.value = [];
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '批量彻底删除失败'));
  }
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(() => {
  void loadCategories();
  void load();
});
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <div class="bg-card rounded-lg p-4">
        <div class="flex flex-wrap items-center gap-3">
          <Input
            v-model:value="filters.keyword"
            allow-clear
            placeholder="文档名称或编号"
            style="width: 220px"
            @press-enter="handleSearch"
          />
          <TreeSelect
            v-model:value="filters.categoryId"
            class="w-52"
            :tree-data="[
              { label: '全部分类', value: 'ALL' },
              ...categorySelectOptions(categories),
            ]"
            tree-default-expand-all
          />
          <Space>
            <Button type="primary" @click="handleSearch">查询</Button>
            <Button @click="handleReset">重置</Button>
          </Space>
          <div class="ml-auto flex gap-2">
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
              <Button danger :disabled="!hasSelection || !canPurge"
                >批量彻底删除</Button
              >
            </Popconfirm>
          </div>
        </div>
      </div>

      <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg p-3">
        <Alert
          v-if="error"
          class="mb-3"
          :message="error"
          type="error"
          show-icon
        />
        <Spin :spinning="loading">
          <Table
            :columns="columns"
            :data-source="rows"
            :loading="loading"
            :pagination="{
              current: page.pageNum,
              pageSize: page.pageSize,
              total: page.total,
              showSizeChanger: true,
              showTotal: (total: number) => `共 ${total} 条`,
            }"
            :row-selection="{
              selectedRowKeys: selectedKeys,
              onChange: handleSelectionChange,
            }"
            row-key="id"
            size="small"
            @change="handleTableChange"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'name'">
                <div class="font-medium">{{ record.name }}</div>
                <div class="text-muted-foreground text-xs">
                  {{ record.code }}
                </div>
              </template>
              <template v-else-if="column.key === 'fileSize'">
                {{ formatFileSize(record.fileSize) }}
              </template>
              <template v-else-if="column.key === 'categoryName'">
                {{ record.categoryName || '-' }}
              </template>
              <template v-else-if="column.key === 'ownerName'">
                {{ record.ownerName || record.ownerId }}
              </template>
              <template v-else-if="column.key === 'deletedByName'">
                {{ record.deletedByName || '-' }}
              </template>
              <template v-else-if="column.key === 'deletedTime'">
                {{ formatTime(record.deletedTime) }}
              </template>
              <template v-else-if="column.key === 'action'">
                <Space size="small">
                  <Button
                    v-if="canPreview"
                    size="small"
                    type="link"
                    @click="previewDocument = record"
                    >预览</Button
                  >
                  <Button
                    v-if="canDownload"
                    size="small"
                    type="link"
                    @click="handleDownload(record)"
                    >下载</Button
                  >
                  <Button
                    v-if="canRestore"
                    size="small"
                    type="link"
                    @click="handleRestore(record)"
                    >恢复</Button
                  >
                  <Popconfirm
                    v-if="canPurge"
                    title="彻底删除后不可恢复，确认继续？"
                    @confirm="handlePurge(record)"
                  >
                    <Button danger size="small" type="link">彻底删除</Button>
                  </Popconfirm>
                </Space>
              </template>
            </template>
          </Table>
          <Empty
            v-if="!loading && rows.length === 0"
            description="回收站为空"
          />
        </Spin>
      </div>
    </div>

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
