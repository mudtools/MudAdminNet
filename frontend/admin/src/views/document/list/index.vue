<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentItem,
  DocumentStatus,
  DocumentTag,
} from '@/api/document/model';

import { computed, h, onMounted, reactive, ref } from 'vue';

import {
  documentArchive,
  documentBatchDownload,
  documentBatchMove,
  documentCategoryTree,
  documentDownload,
  documentList,
  documentPublish,
  documentRemove,
  documentShareCreate,
  documentTagList,
  documentUpdate,
  documentUpload,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import OfficePreview from '@/components/office-preview/index.vue';
import { downloadFileFromBlob } from '@/utils/download';
import {
  buildCategoryTree,
  categorySelectOptions,
  documentDownloadName,
  documentStatusMeta,
  errorMessage,
  formatFileSize,
} from '@/views/document/shared';
import {
  AppstoreOutlined,
  BarsOutlined,
  DeleteOutlined,
  DownloadOutlined,
  FolderAddOutlined,
  MoreOutlined,
  ReloadOutlined,
  SearchOutlined,
  ShareAltOutlined,
  SwapOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  Card,
  Checkbox,
  Dropdown,
  Empty,
  Input,
  InputNumber,
  message,
  Modal,
  Popconfirm,
  Segmented,
  Select,
  Space,
  Spin,
  Table,
  Tag,
  TreeSelect,
} from 'antdv-next';

import PermissionModal from '../permission/permission-modal.vue';
import { useToolbarOverflow } from './use-toolbar-overflow';

defineOptions({ name: 'DocumentList' });

const { hasAccessByCodes } = useAccess();
const canList = hasAccessByCodes(['document:list']);
const canUpload = hasAccessByCodes(['document:document:upload']);
const canEdit = hasAccessByCodes(['document:document:edit']);
const canRemove = hasAccessByCodes(['document:document:remove']);
const canPreview = hasAccessByCodes(['document:document:preview']);
const canDownload = hasAccessByCodes(['document:document:download']);
const canShare = hasAccessByCodes(['document:document:share']);
const canPublish = hasAccessByCodes(['document:document:publish']);
const canArchive = hasAccessByCodes(['document:document:archive']);
const canSetPermission = hasAccessByCodes(['document:permission:set']);
const canAddCategory = hasAccessByCodes(['document:category:add']);

const rows = ref<DocumentItem[]>([]);
const categories = ref<DocumentCategory[]>([]);
const tags = ref<DocumentTag[]>([]);
const loading = ref(false);
const error = ref('');
const lookupWarning = ref('');
const selectedKeys = ref<string[]>([]);
const viewMode = ref<'card' | 'table'>('card');
const filters = reactive({
  categoryId: 'ALL',
  keyword: '',
  status: null as DocumentStatus | null,
  tagIds: [] as string[],
});
const page = reactive({ pageNum: 1, pageSize: 12, total: 0 });

const formOpen = ref(false);
const formMode = ref<'edit' | 'upload'>('upload');
const editing = ref<DocumentItem | null>(null);
const savingForm = ref(false);
const selectedFile = ref<File | null>(null);
const formData = reactive({
  categoryId: '',
  name: '',
  tagIds: [] as string[],
});

const moveOpen = ref(false);
const moving = ref(false);
const moveCategoryId = ref('');

const shareOpen = ref(false);
const sharing = ref(false);
const shareDocuments = ref<DocumentItem[]>([]);
const shareForm = reactive({
  expireDays: 7,
  maxVisit: null as null | number,
  password: '',
});

const previewDocument = ref<DocumentItem | null>(null);
const permissionDocument = ref<DocumentItem | null>(null);
const permissionOpen = ref(false);
const batchDownloading = ref(false);
const fileInputRef = ref<HTMLInputElement>();

const hasSelection = computed(() => selectedKeys.value.length > 0);
const selectedRows = computed(() =>
  rows.value.filter((row) => selectedKeys.value.includes(String(row.id))),
);
const tagOptions = computed(() =>
  tags.value.map((tag) => ({ label: tag.name, value: String(tag.id) })),
);

// 操作工具栏溢出收纳：空间不足的批量操作收进「更多」下拉
const batchToolbarRef = ref<HTMLElement>();
const { hiddenKeys } = useToolbarOverflow(batchToolbarRef);

const batchActionDisabled = computed(() => ({
  download: !hasSelection.value || !canDownload,
  move: !hasSelection.value || !canEdit,
  remove: !hasSelection.value || !canRemove,
  share: !hasSelection.value || !canShare,
}));

const moreMenuItems = computed(() => {
  const items = [
    {
      key: 'remove',
      label: '批量删除',
      danger: true,
      disabled: batchActionDisabled.value.remove,
      icon: h(DeleteOutlined),
    },
    {
      key: 'download',
      label: '批量下载',
      disabled: batchActionDisabled.value.download,
      icon: h(DownloadOutlined),
    },
    {
      key: 'share',
      label: '批量分享',
      disabled: batchActionDisabled.value.share,
      icon: h(ShareAltOutlined),
    },
    {
      key: 'move',
      label: '批量转移',
      disabled: batchActionDisabled.value.move,
      icon: h(SwapOutlined),
    },
  ];
  return items.filter((item) => hiddenKeys.value.includes(item.key));
});

function handleMoreAction(key: string) {
  if (key === 'remove') {
    if (batchActionDisabled.value.remove) {
      return;
    }
    Modal.confirm({
      title: '确认将选中文档移入回收站？',
      okType: 'danger',
      onOk: () => handleBatchRemove(),
    });
    return;
  }
  if (key === 'download') {
    if (batchActionDisabled.value.download) {
      return;
    }
    void handleBatchDownload();
    return;
  }
  if (key === 'share') {
    if (batchActionDisabled.value.share) {
      return;
    }
    openBatchShare();
    return;
  }
  if (key === 'move') {
    if (batchActionDisabled.value.move) {
      return;
    }
    openMove();
  }
}

const columns = [
  { title: '文档名称', dataIndex: 'name', key: 'name', minWidth: 240 },
  { title: '分类', dataIndex: 'categoryName', key: 'categoryName', width: 130 },
  { title: '标签', key: 'tags', width: 180 },
  { title: '知识库', key: 'knowledge', width: 150 },
  { title: '状态', dataIndex: 'status', key: 'status', width: 100 },
  { title: '大小', dataIndex: 'fileSize', key: 'fileSize', width: 100 },
  { title: '所有者', dataIndex: 'ownerName', key: 'ownerName', width: 120 },
  { title: '更新时间', dataIndex: 'updateTime', key: 'updateTime', width: 170 },
  { title: '操作', key: 'action', width: 330 },
];

const knowledgeStatusMeta: Record<string, { color: string; label: string }> = {
  Pending: { color: 'default', label: '待索引' },
  Processing: { color: 'processing', label: '索引中' },
  Ready: { color: 'success', label: '已索引' },
  Failed: { color: 'error', label: '索引失败' },
};

function knowledgeStatusLabel(status: string) {
  return knowledgeStatusMeta[status]?.label ?? status;
}

async function loadLookups() {
  const results = await Promise.allSettled([
    documentCategoryTree(),
    documentTagList({ pageNum: 1, pageSize: 100 }),
  ]);
  const [categoryResult, tagResult] = results;
  if (categoryResult.status === 'fulfilled') {
    categories.value = buildCategoryTree(categoryResult.value ?? []);
  }
  if (tagResult.status === 'fulfilled') {
    tags.value = tagResult.value.rows ?? [];
  }
  const failed = results.find((item) => item.status === 'rejected');
  lookupWarning.value = failed
    ? '分类或标签选项加载失败，列表仍可查询，但筛选选项可能不完整。'
    : '';
}

async function load() {
  if (!canList) {
    rows.value = [];
    page.total = 0;
    return;
  }
  loading.value = true;
  error.value = '';
  try {
    const result = await documentList({
      categoryId: filters.categoryId === 'ALL' ? undefined : filters.categoryId,
      keyword: filters.keyword.trim() || undefined,
      pageNum: page.pageNum,
      pageSize: page.pageSize,
      status: filters.status || undefined,
      tagIds: filters.tagIds.length ? filters.tagIds : undefined,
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
    error.value = errorMessage(caught, '文档列表加载失败');
  } finally {
    loading.value = false;
  }
}

function clearSelection() {
  selectedKeys.value = [];
}

function handleSearch() {
  page.pageNum = 1;
  clearSelection();
  void load();
}

function handleReset() {
  filters.categoryId = 'ALL';
  filters.keyword = '';
  filters.status = null;
  filters.tagIds = [];
  handleSearch();
}

function handleTableChange(pagination: {
  current?: number;
  pageSize?: number;
}) {
  page.pageNum = pagination.current ?? 1;
  page.pageSize = pagination.pageSize ?? 12;
  clearSelection();
  void load();
}

function handleSelectionChange(keys: (number | string)[]) {
  selectedKeys.value = [...new Set(keys.map(String))];
}

function setCardSelected(id: string, checked: boolean) {
  if (checked) {
    selectedKeys.value = [...new Set([...selectedKeys.value, String(id)])];
  } else {
    selectedKeys.value = selectedKeys.value.filter((key) => key !== String(id));
  }
}

function handleViewModeChange() {
  clearSelection();
}

function openUpload() {
  formMode.value = 'upload';
  editing.value = null;
  selectedFile.value = null;
  formData.categoryId =
    filters.categoryId !== 'ALL'
      ? filters.categoryId
      : categories.value[0]?.id || '';
  formData.name = '';
  formData.tagIds = [...filters.tagIds];
  formOpen.value = true;
}

function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) {
    return;
  }
  selectedFile.value = file;
  if (!formData.name.trim()) {
    formData.name = file.name.replace(/\.[^.]+$/, '');
  }
}

function openEdit(record: DocumentItem) {
  formMode.value = 'edit';
  editing.value = record;
  selectedFile.value = null;
  formData.categoryId = String(record.categoryId);
  formData.name = record.name;
  formData.tagIds = [
    ...(record.tagIds ?? record.tags?.map((tag) => String(tag.id)) ?? []),
  ];
  formOpen.value = true;
}

async function handleSaveForm() {
  if (!formData.categoryId) {
    message.error('请选择文档分类');
    return;
  }
  if (!formData.name.trim()) {
    message.error('请输入文档名称');
    return;
  }
  if (formMode.value === 'upload' && !selectedFile.value) {
    message.error('请选择要上传的文件');
    return;
  }

  savingForm.value = true;
  try {
    if (formMode.value === 'edit' && editing.value) {
      await documentUpdate(editing.value.id, {
        categoryId: formData.categoryId,
        id: editing.value.id,
        name: formData.name.trim(),
        tagIds: formData.tagIds.map(String),
        version: editing.value.version,
      });
    } else if (selectedFile.value) {
      await documentUpload({
        categoryId: formData.categoryId,
        file: selectedFile.value,
        name: formData.name.trim(),
        tagIds: formData.tagIds.map(String),
      });
    }
    message.success(
      formMode.value === 'upload' ? '文档上传成功' : '文档已更新',
    );
    formOpen.value = false;
    page.pageNum = 1;
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '文档保存失败'));
  } finally {
    savingForm.value = false;
  }
}

async function handleDownload(record: DocumentItem) {
  try {
    const blob = await documentDownload(record.id);
    downloadFileFromBlob({
      fileName: documentDownloadName(record.name, record.fileSuffix),
      source: blob,
    });
  } catch (caught) {
    message.error(errorMessage(caught, '文档下载失败'));
  }
}

async function handleBatchDownload() {
  if (!hasSelection.value) {
    return;
  }
  batchDownloading.value = true;
  try {
    const blob = await documentBatchDownload(selectedKeys.value);
    downloadFileFromBlob({ fileName: 'documents.zip', source: blob });
  } catch (caught) {
    message.error(errorMessage(caught, '批量下载失败'));
  } finally {
    batchDownloading.value = false;
  }
}

async function handleBatchRemove() {
  if (!hasSelection.value) {
    return;
  }
  try {
    await documentRemove(selectedKeys.value);
    message.success(`已将 ${selectedKeys.value.length} 个文档移入回收站`);
    clearSelection();
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '批量删除失败'));
  }
}

async function handleRemove(record: DocumentItem) {
  try {
    await documentRemove([record.id]);
    message.success('文档已移入回收站');
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '文档删除失败'));
  }
}

function openMove() {
  if (!hasSelection.value) {
    return;
  }
  moveCategoryId.value = '';
  moveOpen.value = true;
}

async function handleBatchMove() {
  if (!hasSelection.value) {
    return;
  }
  if (!moveCategoryId.value) {
    message.error('请选择目标分类');
    return;
  }
  moving.value = true;
  try {
    await documentBatchMove({
      categoryId: moveCategoryId.value,
      ids: selectedKeys.value,
    });
    message.success(`已转移 ${selectedKeys.value.length} 个文档`);
    moveOpen.value = false;
    clearSelection();
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '批量转移失败'));
  } finally {
    moving.value = false;
  }
}

function openShare(documents: DocumentItem[]) {
  if (documents.length === 0) {
    return;
  }
  shareDocuments.value = documents;
  shareForm.expireDays = 7;
  shareForm.maxVisit = null;
  shareForm.password = '';
  shareOpen.value = true;
}

function openBatchShare() {
  openShare(selectedRows.value);
}

async function handleShareSubmit() {
  if (shareDocuments.value.length === 0) {
    return;
  }
  sharing.value = true;
  try {
    const expireTime = new Date(
      Date.now() + shareForm.expireDays * 24 * 60 * 60 * 1000,
    ).toISOString();
    const results = await Promise.allSettled(
      shareDocuments.value.map((document) =>
        documentShareCreate({
          documentId: document.id,
          expireTime,
          maxVisit:
            shareForm.maxVisit === null ? null : String(shareForm.maxVisit),
          password: shareForm.password.trim() || null,
        }),
      ),
    );
    const successCount = results.filter(
      (item) => item.status === 'fulfilled',
    ).length;
    const failedCount = results.length - successCount;
    if (failedCount === 0) {
      message.success(`已创建 ${successCount} 个分享`);
    } else {
      message.error(`成功创建 ${successCount} 个，失败 ${failedCount} 个`);
    }
    shareOpen.value = false;
  } finally {
    sharing.value = false;
  }
}

async function handleStatusAction(record: DocumentItem) {
  try {
    if (record.status === 'Draft') {
      await documentPublish(record.id, record.version);
      message.success('文档已发布');
    } else if (record.status === 'Archived') {
      await documentArchive(record.id, record.version, false);
      message.success('文档已重新发布');
    } else {
      await documentArchive(record.id, record.version, true);
      message.success('文档已归档');
    }
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '文档状态更新失败'));
  }
}

function openPermission(record: DocumentItem) {
  permissionDocument.value = record;
  permissionOpen.value = true;
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

function previousPage() {
  if (page.pageNum <= 1) {
    return;
  }
  page.pageNum -= 1;
  clearSelection();
  void load();
}

function nextPage() {
  if (page.pageNum * page.pageSize >= page.total) {
    return;
  }
  page.pageNum += 1;
  clearSelection();
  void load();
}

onMounted(() => {
  void loadLookups();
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
            class="w-48"
            :tree-data="[
              { label: '全部分类', value: 'ALL' },
              ...categorySelectOptions(categories),
            ]"
            tree-default-expand-all
          />
          <Select
            v-model:value="filters.tagIds"
            class="w-52"
            mode="multiple"
            allow-clear
            :options="tagOptions"
            option-filter-prop="label"
            placeholder="全部标签"
            show-search
          />
          <Select
            v-model:value="filters.status"
            class="w-32"
            allow-clear
            placeholder="全部状态"
            :options="[
              { label: '草稿', value: 'Draft' },
              { label: '已发布', value: 'Published' },
              { label: '已归档', value: 'Archived' },
            ]"
          />
          <Space>
            <Button
              :icon="h(SearchOutlined)"
              type="primary"
              @click="handleSearch"
              >查询</Button
            >
            <Button :icon="h(ReloadOutlined)" @click="handleReset">重置</Button>
          </Space>
          <Segmented
            v-model:value="viewMode"
            class="ml-auto"
            :options="[
              { label: '卡片', value: 'card', icon: h(AppstoreOutlined) },
              { label: '列表', value: 'table', icon: h(BarsOutlined) },
            ]"
            @change="handleViewModeChange"
          />
        </div>
      </div>

      <div
        class="bg-card flex items-center gap-2 overflow-hidden rounded-lg p-3"
      >
        <Button
          v-if="canUpload"
          :icon="h(UploadOutlined)"
          type="primary"
          @click="openUpload"
        >
          上传文档
        </Button>
        <Button
          v-if="canAddCategory"
          :icon="h(FolderAddOutlined)"
          @click="$router.push('/document/category')"
        >
          新建分类
        </Button>
        <span class="bg-border mx-1 h-5 w-px shrink-0" />
        <div
          ref="batchToolbarRef"
          class="flex min-w-0 flex-1 items-center gap-2 overflow-hidden"
        >
          <Popconfirm
            v-if="!hiddenKeys.includes('remove')"
            title="确认将选中文档移入回收站？"
            @confirm="handleBatchRemove"
          >
            <Button
              :disabled="!hasSelection || !canRemove"
              :icon="h(DeleteOutlined)"
              danger
              data-toolbar-key="remove"
            >
              批量删除
            </Button>
          </Popconfirm>
          <Button
            v-if="!hiddenKeys.includes('download')"
            :disabled="!hasSelection || !canDownload"
            :icon="h(DownloadOutlined)"
            :loading="batchDownloading"
            data-toolbar-key="download"
            @click="handleBatchDownload"
          >
            批量下载
          </Button>
          <Button
            v-if="!hiddenKeys.includes('share')"
            :disabled="!hasSelection || !canShare"
            :icon="h(ShareAltOutlined)"
            data-toolbar-key="share"
            @click="openBatchShare"
          >
            批量分享
          </Button>
          <Button
            v-if="!hiddenKeys.includes('move')"
            :disabled="!hasSelection || !canEdit"
            :icon="h(SwapOutlined)"
            data-toolbar-key="move"
            @click="openMove"
          >
            批量转移
          </Button>
          <Dropdown
            v-if="moreMenuItems.length"
            :menu="{
              items: moreMenuItems,
              onClick: (info: { key: number | string }) =>
                handleMoreAction(String(info.key)),
            }"
            :trigger="['click']"
          >
            <Button :icon="h(MoreOutlined)">更多</Button>
          </Dropdown>
        </div>
        <span class="text-muted-foreground ml-auto shrink-0 text-xs">
          已选 {{ selectedKeys.length }} 项
        </span>
      </div>

      <Alert
        v-if="lookupWarning"
        class="shrink-0"
        :message="lookupWarning"
        type="warning"
        show-icon
      />
      <Alert
        v-if="error"
        class="shrink-0"
        :message="error"
        type="error"
        show-icon
      />

      <div class="bg-card min-h-0 flex-1 overflow-auto rounded-lg p-3">
        <Spin :spinning="loading">
          <Empty v-if="!canList" description="无权查看文档列表" />
          <Empty
            v-else-if="!loading && rows.length === 0"
            description="暂无文档，请上传或调整筛选条件"
          />

          <div
            v-else-if="viewMode === 'card'"
            class="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-3 2xl:grid-cols-4"
          >
            <Card
              v-for="record in rows"
              :key="record.id"
              size="small"
              :class="
                selectedKeys.includes(String(record.id)) ? 'border-primary' : ''
              "
            >
              <div class="flex items-start gap-2">
                <Checkbox
                  :checked="selectedKeys.includes(String(record.id))"
                  @update:checked="
                    (checked) =>
                      setCardSelected(String(record.id), Boolean(checked))
                  "
                />
                <div class="min-w-0 flex-1">
                  <div class="truncate font-medium" :title="record.name">
                    {{ record.name }}
                  </div>
                  <div class="text-muted-foreground truncate text-xs">
                    {{ record.code }}
                  </div>
                </div>
                <Tag :color="documentStatusMeta[record.status].color">
                  {{ documentStatusMeta[record.status].label }}
                </Tag>
              </div>
              <div class="mt-3 flex flex-wrap items-center gap-2 text-xs">
                <Tag>{{ record.categoryName || '未分类' }}</Tag>
                <Tag
                  v-for="tag in record.tags || []"
                  :key="tag.id"
                  :color="tag.color"
                >
                  {{ tag.name }}
                </Tag>
                <Tag
                  v-for="item in record.knowledgeImports || []"
                  :key="`knowledge-${item.knowledgeId}`"
                  :color="knowledgeStatusMeta[item.status]?.color"
                  :title="`${item.knowledgeName}：${knowledgeStatusLabel(item.status)}`"
                >
                  知识库 · {{ item.knowledgeName }}
                </Tag>
              </div>
              <div
                class="text-muted-foreground mt-3 grid grid-cols-2 gap-1 text-xs"
              >
                <span>大小：{{ formatFileSize(record.fileSize) }}</span>
                <span>所有者：{{ record.ownerName || record.ownerId }}</span>
                <span class="col-span-2"
                  >更新：{{ formatTime(record.updateTime) }}</span
                >
              </div>
              <div class="mt-3 flex flex-wrap gap-1 border-t pt-2">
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
                  v-if="canEdit"
                  size="small"
                  type="link"
                  @click="openEdit(record)"
                  >编辑</Button
                >
                <Button
                  v-if="record.status === 'Draft' ? canPublish : canArchive"
                  size="small"
                  type="link"
                  @click="handleStatusAction(record)"
                >
                  {{
                    record.status === 'Draft'
                      ? '发布'
                      : record.status === 'Archived'
                        ? '重新发布'
                        : '归档'
                  }}
                </Button>
                <Button
                  v-if="canShare"
                  size="small"
                  type="link"
                  @click="openShare([record])"
                  >分享</Button
                >
                <Button
                  v-if="canSetPermission"
                  size="small"
                  type="link"
                  @click="openPermission(record)"
                  >权限</Button
                >
                <Popconfirm
                  title="确认将文档移入回收站？"
                  @confirm="handleRemove(record)"
                >
                  <Button v-if="canRemove" danger size="small" type="link"
                    >删除</Button
                  >
                </Popconfirm>
              </div>
            </Card>
          </div>

          <Table
            v-else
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
              <template v-else-if="column.key === 'categoryName'">
                {{ record.categoryName || '-' }}
              </template>
              <template v-else-if="column.key === 'tags'">
                <Tag
                  v-for="tag in record.tags || []"
                  :key="tag.id"
                  :color="tag.color"
                  >{{ tag.name }}</Tag
                >
                <span
                  v-if="!record.tags?.length"
                  class="text-muted-foreground text-xs"
                  >-</span
                >
              </template>
              <template v-else-if="column.key === 'knowledge'">
                <Tag
                  v-for="item in record.knowledgeImports || []"
                  :key="item.knowledgeId"
                  :color="knowledgeStatusMeta[item.status]?.color"
                  :title="`${item.knowledgeName}：${knowledgeStatusLabel(item.status)}${item.lastError ? `（${item.lastError}）` : ''}`"
                >
                  {{ item.knowledgeName }} ·
                  {{ knowledgeStatusLabel(item.status) }}
                </Tag>
                <span
                  v-if="!record.knowledgeImports?.length"
                  class="text-muted-foreground text-xs"
                  >-</span
                >
              </template>
              <template v-else-if="column.key === 'status'">
                <Tag :color="documentStatusMeta[record.status].color">
                  {{ documentStatusMeta[record.status].label }}
                </Tag>
              </template>
              <template v-else-if="column.key === 'fileSize'">
                {{ formatFileSize(record.fileSize) }}
              </template>
              <template v-else-if="column.key === 'ownerName'">
                {{ record.ownerName || record.ownerId }}
              </template>
              <template v-else-if="column.key === 'updateTime'">
                {{ formatTime(record.updateTime) }}
              </template>
              <template v-else-if="column.key === 'action'">
                <Space size="small" wrap>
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
                    v-if="canEdit"
                    size="small"
                    type="link"
                    @click="openEdit(record)"
                    >编辑</Button
                  >
                  <Button
                    v-if="record.status === 'Draft' ? canPublish : canArchive"
                    size="small"
                    type="link"
                    @click="handleStatusAction(record)"
                  >
                    {{
                      record.status === 'Draft'
                        ? '发布'
                        : record.status === 'Archived'
                          ? '重新发布'
                          : '归档'
                    }}
                  </Button>
                  <Button
                    v-if="canShare"
                    size="small"
                    type="link"
                    @click="openShare([record])"
                    >分享</Button
                  >
                  <Button
                    v-if="canSetPermission"
                    size="small"
                    type="link"
                    @click="openPermission(record)"
                    >权限</Button
                  >
                  <Popconfirm
                    title="确认将文档移入回收站？"
                    @confirm="handleRemove(record)"
                  >
                    <Button v-if="canRemove" danger size="small" type="link"
                      >删除</Button
                    >
                  </Popconfirm>
                </Space>
              </template>
            </template>
          </Table>

          <div
            v-if="viewMode === 'card' && rows.length > 0"
            class="mt-3 flex justify-end"
          >
            <Space>
              <Button :disabled="page.pageNum <= 1" @click="previousPage"
                >上一页</Button
              >
              <span class="text-sm"
                >{{ page.pageNum }} /
                {{ Math.max(1, Math.ceil(page.total / page.pageSize)) }}</span
              >
              <Button
                :disabled="page.pageNum * page.pageSize >= page.total"
                @click="nextPage"
              >
                下一页
              </Button>
            </Space>
          </div>
        </Spin>
      </div>
    </div>

    <Modal
      :confirm-loading="savingForm"
      :open="formOpen"
      :title="formMode === 'upload' ? '上传文档' : '编辑文档'"
      width="560px"
      @cancel="formOpen = false"
      @ok="handleSaveForm"
    >
      <div class="flex flex-col gap-4">
        <div v-if="formMode === 'upload'">
          <input
            ref="fileInputRef"
            class="hidden"
            type="file"
            @change="handleFileChange"
          />
          <Button @click="fileInputRef?.click()">选择文件</Button>
          <div v-if="selectedFile" class="mt-2 text-sm">
            {{ selectedFile.name }} · {{ formatFileSize(selectedFile.size) }}
          </div>
        </div>
        <div>
          <div class="mb-1 text-sm">文档名称</div>
          <Input v-model:value="formData.name" :maxlength="255" allow-clear />
        </div>
        <div>
          <div class="mb-1 text-sm">分类</div>
          <TreeSelect
            v-model:value="formData.categoryId"
            class="w-full"
            :tree-data="categorySelectOptions(categories)"
            tree-default-expand-all
            placeholder="请选择分类"
          />
        </div>
        <div>
          <div class="mb-1 text-sm">标签</div>
          <Select
            v-model:value="formData.tagIds"
            class="w-full"
            mode="multiple"
            allow-clear
            :options="tagOptions"
            option-filter-prop="label"
            placeholder="请选择标签"
            show-search
          />
        </div>
      </div>
    </Modal>

    <Modal
      :confirm-loading="moving"
      :open="moveOpen"
      title="批量转移分类"
      width="480px"
      @cancel="moveOpen = false"
      @ok="handleBatchMove"
    >
      <TreeSelect
        v-model:value="moveCategoryId"
        class="w-full"
        :tree-data="categorySelectOptions(categories)"
        tree-default-expand-all
        placeholder="请选择目标分类"
      />
    </Modal>

    <Modal
      :confirm-loading="sharing"
      :open="shareOpen"
      :title="
        shareDocuments.length > 1
          ? `批量分享 ${shareDocuments.length} 个文档`
          : '创建分享'
      "
      width="520px"
      @cancel="shareOpen = false"
      @ok="handleShareSubmit"
    >
      <div class="flex flex-col gap-4">
        <div class="text-muted-foreground text-xs">
          分享链接仅包含高熵分享码；提取码通过 POST Body 提交，不进入 URL。
        </div>
        <div>
          <div class="mb-1 text-sm">有效期（天）</div>
          <InputNumber
            v-model:value="shareForm.expireDays"
            :min="1"
            :max="365"
            class="w-full"
          />
        </div>
        <div>
          <div class="mb-1 text-sm">最大访问次数</div>
          <InputNumber
            v-model:value="shareForm.maxVisit"
            :min="1"
            class="w-full"
            placeholder="不限制"
          />
        </div>
        <div>
          <div class="mb-1 text-sm">提取码</div>
          <Input
            v-model:value="shareForm.password"
            :maxlength="50"
            allow-clear
            placeholder="留空表示无需提取码"
          />
        </div>
      </div>
    </Modal>

    <Modal
      :footer="null"
      :open="Boolean(previewDocument)"
      title="文档预览"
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
      />
    </Modal>

    <PermissionModal
      v-model:open="permissionOpen"
      :document="permissionDocument"
      @saved="load"
    />
  </Page>
</template>
