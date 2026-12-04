<script setup lang="ts">
import type {
  AllowedDocumentAction,
  DocumentCategory,
  DocumentItem,
  DocumentPolicy,
  DocumentScope,
  DocumentStatus,
} from '@mud/contracts/document';
import type { SearchField } from '@mud/ui/business';
import type { TableColumnsType } from 'antdv-next';

import { computed, onMounted, ref, watch } from 'vue';

import { documentApi } from '@/api/document';
import {
  DeleteOutlined,
  DownloadOutlined,
  EditOutlined,
  EyeOutlined,
  ReloadOutlined,
  ShareAltOutlined,
  StarFilled,
  StarOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import {
  DEFAULT_BATCH_OPERATION_MAX_COUNT,
  documentStatusTag,
  flattenCategories,
  formatFileSize,
} from '@mud/foundation/document';
import { DataTable, Page, SearchForm } from '@mud/ui/business';
import {
  Button,
  Input,
  message,
  Modal,
  Select,
  Space,
  Tag,
  Tooltip,
} from 'antdv-next';
import dayjs from 'dayjs';

import DocumentPreviewModal from './document-preview-modal.vue';
import DocumentShareModal from './document-share-modal.vue';

const props = withDefaults(
  defineProps<{
    canUpload?: boolean;
    description: string;
    icon?: string;
    scope: DocumentScope;
    title: string;
  }>(),
  { canUpload: true },
);

const loading = ref(false);
const rows = ref<DocumentItem[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);
const keyword = ref('');
const categoryId = ref<string>();
const status = ref<DocumentStatus>();
const categories = ref<DocumentCategory[]>([]);
const policy = ref<DocumentPolicy>();
const uploadCategoryId = ref<string>();
const uploading = ref(false);

const previewOpen = ref(false);
const previewRecord = ref<DocumentItem>();
const shareOpen = ref(false);
const shareRecord = ref<DocumentItem>();

const editOpen = ref(false);
const editRecord = ref<DocumentItem>();
const editName = ref('');

const fileInput = ref<HTMLInputElement>();

const statusOptions = [
  { label: '草稿', value: 'Draft' },
  { label: '已发布', value: 'Published' },
  { label: '已归档', value: 'Archived' },
];

const columns: TableColumnsType<DocumentItem> = [
  { dataIndex: 'name', key: 'name', title: '文档', width: 320 },
  { dataIndex: 'status', key: 'status', title: '状态', width: 100 },
  { dataIndex: 'fileSize', key: 'fileSize', title: '大小', width: 110 },
  { dataIndex: 'ownerName', key: 'ownerName', title: '所有者', width: 130 },
  { dataIndex: 'updateTime', key: 'updateTime', title: '更新时间', width: 170 },
  { key: 'actions', title: '操作', width: 230 },
];

const categoryOptions = computed(() =>
  flattenCategories(categories.value).map((item) => ({
    label: item.name,
    value: String(item.id),
  })),
);

/** 高级筛选字段：分类与状态，随分类树加载更新选项 */
const fields = computed<SearchField[]>(() => [
  {
    label: '分类',
    name: 'categoryId',
    options: categoryOptions.value,
    placeholder: '全部分类',
    type: 'select',
  },
  {
    label: '状态',
    name: 'status',
    options: statusOptions,
    placeholder: '全部状态',
    type: 'select',
  },
]);

const statusMeta = documentStatusTag;

function can(record: DocumentItem, action: AllowedDocumentAction) {
  return record.allowedActions?.includes(action) ?? false;
}

async function loadPolicy() {
  try {
    policy.value = await documentApi.documentPolicy();
  } catch {
    policy.value = undefined;
  }
}

async function loadCategories() {
  try {
    categories.value = await documentApi.documentCategoryTree();
    uploadCategoryId.value ||= flattenCategories(categories.value)[0]?.id;
  } catch {
    categories.value = [];
  }
}

async function load() {
  loading.value = true;
  try {
    const result = await documentApi.documentList({
      categoryId: categoryId.value,
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize: pageSize.value,
      scope: props.scope,
      status: status.value,
    });
    rows.value = result.rows;
    total.value = result.total;
  } catch (error) {
    message.error(error instanceof Error ? error.message : '文档列表加载失败');
  } finally {
    loading.value = false;
  }
}

function handleSearch(values: Record<string, any>) {
  keyword.value = String(values.keyword ?? '').trim();
  categoryId.value = values.categoryId;
  status.value = values.status;
  pageNum.value = 1;
  void load();
}

function handleReset() {
  keyword.value = '';
  categoryId.value = undefined;
  status.value = undefined;
  pageNum.value = 1;
  void load();
}

function openPreview(record: DocumentItem) {
  previewRecord.value = record;
  previewOpen.value = true;
}

function openShare(record: DocumentItem) {
  shareRecord.value = record;
  shareOpen.value = true;
}

function openEdit(record: DocumentItem) {
  editRecord.value = record;
  editName.value = record.name;
  editOpen.value = true;
}

async function submitEdit() {
  const record = editRecord.value;
  const name = editName.value.trim();
  if (!record) {
    return;
  }
  if (!name) {
    message.warning('文档名称不能为空');
    return;
  }
  try {
    await documentApi.documentUpdate(record.id, {
      categoryId: record.categoryId,
      id: record.id,
      name,
      tagIds: record.tagIds,
      version: record.version,
    });
    message.success('文档名称已更新');
    editOpen.value = false;
    await load();
  } catch (error) {
    message.error(error instanceof Error ? error.message : '更新文档失败');
  }
}

async function downloadRow(record: DocumentItem) {
  try {
    const blob = await documentApi.documentDownload(record.id);
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = record.name;
    anchor.click();
    URL.revokeObjectURL(url);
  } catch (error) {
    message.error(error instanceof Error ? error.message : '下载文档失败');
  }
}

function removeDocument(record: DocumentItem) {
  Modal.confirm({
    content: `确认将「${record.name}」移入回收站？`,
    okType: 'danger',
    onOk: async () => {
      try {
        await documentApi.documentRemove([record.id]);
        message.success('已移入回收站');
        await load();
      } catch (error) {
        message.error(error instanceof Error ? error.message : '删除文档失败');
      }
    },
    title: '删除文档',
  });
}

async function toggleFavorite(record: DocumentItem) {
  try {
    if (record.favorite) {
      await documentApi.documentFavoriteRemove(record.id);
      record.favorite = false;
      message.success('已取消收藏');
      if (props.scope === 'favorite') {
        await load();
      }
    } else {
      await documentApi.documentFavoriteAdd(record.id);
      record.favorite = true;
      message.success('已加入收藏');
    }
  } catch (error) {
    message.error(error instanceof Error ? error.message : '收藏操作失败');
  }
}

function triggerUpload() {
  if (!uploadCategoryId.value) {
    message.warning('请先在管理端创建文档分类');
    return;
  }
  fileInput.value?.click();
}

function validateFile(file: File): string {
  const maxBytes = Number(policy.value?.maxUploadBytes) || 100 * 1024 * 1024;
  if (file.size > maxBytes) {
    return `文件不能超过 ${formatFileSize(maxBytes)}`;
  }
  const allowed = (policy.value?.allowedExtensions ?? []).map((item) =>
    item.replace(/^\./, '').toLowerCase(),
  );
  if (allowed.length > 0) {
    const suffix = file.name.split('.').pop()?.toLowerCase() ?? '';
    if (!allowed.includes(suffix)) {
      return `不支持的文件类型：${suffix || '未知'}`;
    }
  }
  return '';
}

async function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = '';
  if (!file || !uploadCategoryId.value) {
    return;
  }
  const error = validateFile(file);
  if (error) {
    message.warning(error);
    return;
  }

  uploading.value = true;
  try {
    await documentApi.documentUpload({
      categoryId: uploadCategoryId.value,
      file,
      tagIds: [],
    });
    message.success('上传成功');
    pageNum.value = 1;
    await load();
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '上传失败');
  } finally {
    uploading.value = false;
  }
}

function handlePageChange(page: number, size: number) {
  pageNum.value = page;
  pageSize.value = size;
  void load();
}

function formatTime(value?: null | string) {
  return value ? dayjs(value).format('YYYY-MM-DD HH:mm') : '-';
}

const batchLimit = computed(
  () =>
    policy.value?.batchOperationMaxCount ?? DEFAULT_BATCH_OPERATION_MAX_COUNT,
);

onMounted(async () => {
  await Promise.all([loadPolicy(), loadCategories()]);
  await load();
});

watch(
  () => props.scope,
  () => {
    pageNum.value = 1;
    void load();
  },
);

defineExpose({ batchLimit, load });
</script>

<template>
  <Page
    :description="description"
    :icon="icon"
    :title="title"
    auto-content-height
    content-class="flex min-h-0 flex-col gap-3"
  >
    <template #extra>
      <div class="flex flex-wrap items-center justify-end gap-2">
        <Select
          v-if="props.canUpload"
          v-model:value="uploadCategoryId"
          class="w-44"
          :options="categoryOptions"
          placeholder="上传到分类"
        />
        <Button
          v-if="props.canUpload"
          :loading="uploading"
          type="primary"
          @click="triggerUpload"
        >
          <template #icon><UploadOutlined /></template>
          上传文档
        </Button>
        <Button :loading="loading" @click="load">
          <template #icon><ReloadOutlined /></template>
          刷新
        </Button>
        <input
          ref="fileInput"
          class="hidden"
          type="file"
          @change="handleFileChange"
        />
      </div>
    </template>

    <SearchForm
      class="shrink-0"
      :default-expanded="true"
      :fields="fields"
      :keyword="{ placeholder: '搜索名称或编号' }"
      @reset="handleReset"
      @submit="handleSearch"
    />

    <div
      class="bg-card flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg p-3"
    >
      <DataTable
        :columns="columns"
        :data-source="rows"
        empty-text="暂无文档"
        :loading="loading"
        :pagination="{
          current: pageNum,
          pageSize,
          showTotal: (value: number) => `共 ${value} 个文档`,
          total,
        }"
        :row-key="(record: DocumentItem) => record.id"
        :scroll="{ x: 'max-content' }"
        @change="
          (pagination) =>
            handlePageChange(
              pagination?.current ?? 1,
              pagination?.pageSize ?? 10,
            )
        "
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'name'">
            <div class="flex min-w-0 items-center gap-2">
              <Tag>{{
                (record as DocumentItem).fileSuffix?.toUpperCase() || 'FILE'
              }}</Tag>
              <div class="min-w-0">
                <div
                  class="truncate font-medium"
                  :title="(record as DocumentItem).name"
                >
                  {{ (record as DocumentItem).name }}
                </div>
                <div class="text-muted-foreground text-xs">
                  {{ (record as DocumentItem).code }} ·
                  {{ (record as DocumentItem).categoryName || '未分类' }}
                </div>
              </div>
            </div>
          </template>
          <template v-else-if="column.key === 'status'">
            <Tag :color="statusMeta((record as DocumentItem).status).color">
              {{ statusMeta((record as DocumentItem).status).label }}
            </Tag>
          </template>
          <template v-else-if="column.key === 'fileSize'">
            {{ formatFileSize((record as DocumentItem).fileSize) }}
          </template>
          <template v-else-if="column.key === 'ownerName'">
            {{ (record as DocumentItem).ownerName || '-' }}
          </template>
          <template v-else-if="column.key === 'updateTime'">
            {{ formatTime((record as DocumentItem).updateTime) }}
          </template>
          <template v-else-if="column.key === 'actions'">
            <Space :size="0" wrap>
              <Tooltip v-if="can(record as DocumentItem, 'view')" title="预览">
                <Button
                  type="link"
                  @click="openPreview(record as DocumentItem)"
                >
                  <template #icon><EyeOutlined /></template>
                </Button>
              </Tooltip>
              <Button
                v-if="can(record as DocumentItem, 'download')"
                type="link"
                @click="downloadRow(record as DocumentItem)"
              >
                <template #icon><DownloadOutlined /></template>
              </Button>
              <Tooltip v-if="can(record as DocumentItem, 'share')" title="分享">
                <Button type="link" @click="openShare(record as DocumentItem)">
                  <template #icon><ShareAltOutlined /></template>
                </Button>
              </Tooltip>
              <Tooltip
                v-if="can(record as DocumentItem, 'edit')"
                title="编辑名称"
              >
                <Button type="link" @click="openEdit(record as DocumentItem)">
                  <template #icon><EditOutlined /></template>
                </Button>
              </Tooltip>
              <Tooltip
                :title="
                  (record as DocumentItem).favorite ? '取消收藏' : '加入收藏'
                "
              >
                <Button
                  data-testid="favorite-toggle"
                  type="link"
                  @click="toggleFavorite(record as DocumentItem)"
                >
                  <template #icon>
                    <StarFilled
                      v-if="(record as DocumentItem).favorite"
                      class="text-amber-500"
                    />
                    <StarOutlined v-else />
                  </template>
                </Button>
              </Tooltip>
              <Tooltip
                v-if="can(record as DocumentItem, 'delete')"
                title="删除"
              >
                <Button
                  danger
                  type="link"
                  @click="removeDocument(record as DocumentItem)"
                >
                  <template #icon><DeleteOutlined /></template>
                </Button>
              </Tooltip>
            </Space>
          </template>
        </template>
      </DataTable>
    </div>

    <DocumentPreviewModal v-model:open="previewOpen" :record="previewRecord" />
    <DocumentShareModal
      v-model:open="shareOpen"
      :policy="policy"
      :record="shareRecord"
    />

    <Modal
      v-model:open="editOpen"
      :confirm-loading="false"
      ok-text="保存"
      title="编辑文档名称"
      @ok="submitEdit"
    >
      <Input
        v-model:value="editName"
        :maxlength="200"
        placeholder="请输入文档名称"
        show-count
      />
    </Modal>
  </Page>
</template>
