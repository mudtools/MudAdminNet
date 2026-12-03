<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentItem,
  DocumentStatus,
  DocumentTag,
} from '@/api/document/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import {
  computed,
  h,
  nextTick,
  onMounted,
  reactive,
  ref,
  useTemplateRef,
  watch,
} from 'vue';

import {
  documentArchive,
  documentBatchDownload,
  documentCategoryTree,
  documentDownload,
  documentList,
  documentPublish,
  documentRemove,
  documentTagList,
} from '@/api/document';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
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
  documentFileTypeMeta,
  documentStatusTag,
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
  message,
  Modal,
  Popconfirm,
  Segmented,
  Space,
  Spin,
  Tag,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import PermissionModalComponent from '../permission/permission-modal.vue';
import { columns } from './data';
import DocumentCardActions from './document-card-actions.vue';
import documentEditModal from './document-edit-modal.vue';
import DocumentFileBadge from './document-file-badge.vue';
import documentKnowledgeModal from './document-knowledge-modal.vue';
import documentMoveModal from './document-move-modal.vue';
import documentPreviewModal from './document-preview-modal.vue';
import DocumentSearch from './document-search.vue';
import documentShareModal from './document-share-modal.vue';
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

const searchFormRef = ref<InstanceType<typeof DocumentSearch>>();
/** 最近一次提交的筛选条件，卡片模式翻页时复用 */
const currentValues = ref<Record<string, any>>({});
const categories = ref<DocumentCategory[]>([]);
const tags = ref<DocumentTag[]>([]);
const lookupWarning = ref('');
const selectedKeys = ref<string[]>([]);
const viewMode = ref<'card' | 'table'>('card');
const cardRows = ref<DocumentItem[]>([]);
const cardLoading = ref(false);
const tableLoading = ref(false);
const cardPage = reactive({ pageNum: 1, pageSize: 12, total: 0 });

const batchDownloading = ref(false);

const hasSelection = computed(() => selectedKeys.value.length > 0);
const categoryOptions = computed(() => categorySelectOptions(categories.value));
const tagOptions = computed(() =>
  tags.value.map((tag) => ({ label: tag.name, value: String(tag.id) })),
);

/** 卡片操作需要的权限开关，统一透传给操作区组件 */
const cardPermissions = {
  canArchive,
  canDownload,
  canEdit,
  canPreview,
  canPublish,
  canRemove,
  canSetPermission,
  canShare,
};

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

const knowledgeStatusMeta: Record<string, { color: string; label: string }> = {
  Pending: { color: 'default', label: '待索引' },
  Processing: { color: 'processing', label: '索引中' },
  Ready: { color: 'success', label: '已索引' },
  Failed: { color: 'error', label: '索引失败' },
};

function knowledgeStatusLabel(status: string) {
  return knowledgeStatusMeta[status]?.label ?? status;
}

const gridOptions = withDefaultVxeGridOptions<DocumentItem>({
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
        tableLoading.value = true;
        try {
          return await documentList(
            buildQuery(values, page.currentPage, page.pageSize),
          );
        } finally {
          tableLoading.value = false;
        }
      },
      querySuccess: () => {
        nextTick(syncCheckboxFromSelection);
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
  id: 'document-list-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncSelectionFromGrid,
  checkboxChange: syncSelectionFromGrid,
};

const tableRef = useTemplateRef<VxeGridInstance<DocumentItem>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncSelectionFromGrid,
);

const [DocumentEditModal, documentEditModalApi] = useVbenModal({
  connectedComponent: documentEditModal,
});

const [DocumentMoveModal, documentMoveModalApi] = useVbenModal({
  connectedComponent: documentMoveModal,
});

const [DocumentShareModal, documentShareModalApi] = useVbenModal({
  connectedComponent: documentShareModal,
});

const [DocumentPreviewModal, documentPreviewModalApi] = useVbenModal({
  connectedComponent: documentPreviewModal,
});

const [DocumentKnowledgeModal, documentKnowledgeModalApi] = useVbenModal({
  connectedComponent: documentKnowledgeModal,
});

const [PermissionModal, permissionModalApi] = useVbenModal({
  connectedComponent: PermissionModalComponent,
});

watch(viewMode, async (mode) => {
  if (mode === 'table') {
    await nextTick();
    syncCheckboxFromSelection();
    return;
  }
  syncSelectionFromGrid();
  cardPage.pageNum = 1;
  await loadCards();
});

function buildQuery(
  values: Record<string, any>,
  pageNum: number,
  pageSize: number,
) {
  const keyword = String(values.keyword ?? '').trim();
  const tagIds: string[] = Array.isArray(values.tagIds) ? values.tagIds : [];
  return {
    categoryId:
      values.categoryId && values.categoryId !== 'ALL'
        ? values.categoryId
        : undefined,
    keyword: keyword || undefined,
    pageNum,
    pageSize,
    status: (values.status || undefined) as DocumentStatus | undefined,
    tagIds: tagIds.length ? tagIds : undefined,
  };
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

async function loadCards() {
  if (!canList) {
    cardRows.value = [];
    cardPage.total = 0;
    return;
  }
  cardLoading.value = true;
  try {
    const result = await documentList(
      buildQuery(currentValues.value, cardPage.pageNum, cardPage.pageSize),
    );
    cardRows.value = result?.rows ?? [];
    cardPage.total = Number(result?.total ?? 0);
    const validKeys = new Set(cardRows.value.map((row) => String(row.id)));
    selectedKeys.value = selectedKeys.value.filter((key) => validKeys.has(key));
    if (cardRows.value.length === 0 && cardPage.pageNum > 1) {
      cardPage.pageNum -= 1;
      await loadCards();
    }
  } catch (caught) {
    message.error(errorMessage(caught, '文档列表加载失败'));
  } finally {
    cardLoading.value = false;
  }
}

async function refresh() {
  if (viewMode.value === 'table') {
    await query();
    return;
  }
  await loadCards();
}

function clearSelection() {
  selectedKeys.value = [];
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
}

function getGridSelectedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as DocumentItem[];
}

function getSelectedRows() {
  if (viewMode.value === 'table') {
    return getGridSelectedRows();
  }
  const selected = new Set(selectedKeys.value);
  return cardRows.value.filter((row) => selected.has(String(row.id)));
}

function syncSelectionFromGrid() {
  selectedKeys.value = getGridSelectedRows().map((row) => String(row.id));
}

function syncCheckboxFromSelection() {
  const table = tableRef.value;
  if (!table) {
    return;
  }
  const selected = new Set(selectedKeys.value);
  for (const row of (table.getData() ?? []) as DocumentItem[]) {
    table.setCheckboxRow(row, selected.has(String(row.id)));
  }
}

async function handleSearchSubmit(data: Record<string, any>) {
  currentValues.value = data;
  clearSelection();
  if (viewMode.value === 'table') {
    await reload(data);
    return;
  }
  cardPage.pageNum = 1;
  await loadCards();
}

async function handleSearchReset() {
  currentValues.value = {};
  clearSelection();
  if (viewMode.value === 'table') {
    await reload();
    return;
  }
  cardPage.pageNum = 1;
  await loadCards();
}

function setCardSelected(id: string, checked: boolean) {
  if (checked) {
    selectedKeys.value = [...new Set([...selectedKeys.value, String(id)])];
  } else {
    selectedKeys.value = selectedKeys.value.filter((key) => key !== String(id));
  }
}

// 卡片/列表共用同一份选中态（PRD §7.1）：切换视图不清空已勾选文档。

function openUpload() {
  const values = searchFormRef.value?.getValues() ?? {};
  documentEditModalApi.setData({
    categories: categories.value,
    defaultCategoryId:
      values.categoryId && values.categoryId !== 'ALL'
        ? values.categoryId
        : categories.value[0]?.id,
    defaultTagIds: Array.isArray(values.tagIds) ? values.tagIds : [],
    record: null,
    tagOptions: tagOptions.value,
  });
  documentEditModalApi.open();
}

function openEdit(record: DocumentItem) {
  documentEditModalApi.setData({
    categories: categories.value,
    record,
    tagOptions: tagOptions.value,
  });
  documentEditModalApi.open();
}

function openPreview(record: DocumentItem) {
  documentPreviewModalApi.setData({ document: record });
  documentPreviewModalApi.open();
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
    await refresh();
  } catch (caught) {
    message.error(errorMessage(caught, '批量删除失败'));
  }
}

async function handleRemove(record: DocumentItem) {
  try {
    await documentRemove([record.id]);
    message.success('文档已移入回收站');
    tableRef.value?.setCheckboxRow(record, false);
    selectedKeys.value = selectedKeys.value.filter(
      (key) => key !== String(record.id),
    );
    await refresh();
  } catch (caught) {
    message.error(errorMessage(caught, '文档删除失败'));
  }
}

function openMove() {
  if (!hasSelection.value) {
    return;
  }
  documentMoveModalApi.setData({
    categories: categories.value,
    ids: selectedKeys.value,
  });
  documentMoveModalApi.open();
}

function openShare(documents: DocumentItem[]) {
  if (documents.length === 0) {
    return;
  }
  documentShareModalApi.setData({ documents });
  documentShareModalApi.open();
}

function openBatchShare() {
  openShare(getSelectedRows());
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
    await refresh();
  } catch (caught) {
    message.error(errorMessage(caught, '文档状态更新失败'));
  }
}

function openPermission(record: DocumentItem) {
  permissionModalApi.setData({ document: record });
  permissionModalApi.open();
}

function openKnowledgeImport(documents: DocumentItem[]) {
  if (documents.length === 0) {
    return;
  }
  documentKnowledgeModalApi.setData({ documents });
  documentKnowledgeModalApi.open();
}

function openCardShare(record: DocumentItem) {
  openShare([record]);
}

function openCardKnowledgeImport(record: DocumentItem) {
  openKnowledgeImport([record]);
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

function previousPage() {
  if (cardPage.pageNum <= 1) {
    return;
  }
  cardPage.pageNum -= 1;
  clearSelection();
  void loadCards();
}

function nextPage() {
  if (cardPage.pageNum * cardPage.pageSize >= cardPage.total) {
    return;
  }
  cardPage.pageNum += 1;
  clearSelection();
  void loadCards();
}

onMounted(() => {
  void loadLookups();
  void loadCards();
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
        <DocumentSearch
          ref="searchFormRef"
          :category-options="categoryOptions"
          :tag-options="tagOptions"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <div class="flex w-full min-w-0 items-center gap-2">
              <div
                ref="batchToolbarRef"
                class="flex min-w-0 flex-1 items-center gap-2 overflow-hidden"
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
                <Popconfirm
                  v-if="!hiddenKeys.includes('remove')"
                  title="确认将选中文档移入回收站？"
                  @confirm="handleBatchRemove"
                >
                  <Button
                    danger
                    :disabled="!hasSelection || !canRemove"
                    :icon="h(DeleteOutlined)"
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
              <span class="text-muted-foreground shrink-0 text-xs">
                已选 {{ selectedKeys.length }} 项
              </span>
              <Segmented
                v-model:value="viewMode"
                class="shrink-0"
                :options="[
                  { label: '卡片', value: 'card', icon: h(AppstoreOutlined) },
                  { label: '列表', value: 'table', icon: h(BarsOutlined) },
                ]"
              />
            </div>
          </template>
        </DocumentSearch>

        <Alert
          v-if="lookupWarning"
          class="shrink-0"
          :message="lookupWarning"
          type="warning"
          show-icon
        />

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <div v-if="!canList" class="p-3">
            <Empty description="无权查看文档列表" />
          </div>
          <VxeGrid
            v-else-if="viewMode === 'table'"
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">文档列表</div>
            </template>
            <template #name="{ row }">
              <div class="font-medium">{{ row.name }}</div>
              <div class="text-muted-foreground text-xs">{{ row.code }}</div>
            </template>
            <template #tags="{ row }">
              <Tag
                v-for="tag in row.tags || []"
                :key="tag.id"
                :color="tag.color"
              >
                {{ tag.name }}
              </Tag>
              <span
                v-if="!row.tags?.length"
                class="text-muted-foreground text-xs"
              >
                -
              </span>
            </template>
            <template #knowledge="{ row }">
              <Tag
                v-for="item in row.knowledgeImports || []"
                :key="item.knowledgeId"
                :color="knowledgeStatusMeta[item.status]?.color"
                :title="`${item.knowledgeName}：${knowledgeStatusLabel(item.status)}${item.lastError ? `（${item.lastError}）` : ''}`"
              >
                {{ item.knowledgeName }} ·
                {{ knowledgeStatusLabel(item.status) }}
              </Tag>
              <span
                v-if="!row.knowledgeImports?.length"
                class="text-muted-foreground text-xs"
              >
                -
              </span>
            </template>
            <template #status="{ row }">
              <Tag :color="documentStatusTag(row.status).color">
                {{ documentStatusTag(row.status).label }}
              </Tag>
            </template>
            <template #fileSize="{ row }">
              {{ formatFileSize(row.fileSize) }}
            </template>
            <template #ownerName="{ row }">
              {{ row.ownerName || row.ownerId }}
            </template>
            <template #updateTime="{ row }">
              {{ formatTime(row.updateTime) }}
            </template>
            <template #action="{ row }">
              <Space size="small">
                <Button
                  v-if="canPreview"
                  size="small"
                  type="link"
                  @click="openPreview(row)"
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
                  v-if="canEdit"
                  size="small"
                  type="link"
                  @click="openEdit(row)"
                >
                  编辑
                </Button>
                <Button
                  v-if="row.status === 'Draft' ? canPublish : canArchive"
                  size="small"
                  type="link"
                  @click="handleStatusAction(row)"
                >
                  {{
                    row.status === 'Draft'
                      ? '发布'
                      : row.status === 'Archived'
                        ? '重新发布'
                        : '归档'
                  }}
                </Button>
                <Button
                  v-if="canShare"
                  size="small"
                  type="link"
                  @click="openShare([row])"
                >
                  分享
                </Button>
                <Button
                  v-if="canSetPermission"
                  size="small"
                  type="link"
                  @click="openPermission(row)"
                >
                  权限
                </Button>
                <Button
                  v-if="canEdit"
                  size="small"
                  type="link"
                  @click="openKnowledgeImport([row])"
                >
                  导入知识库
                </Button>
                <Popconfirm
                  title="确认将文档移入回收站？"
                  @confirm="handleRemove(row)"
                >
                  <Button v-if="canRemove" danger size="small" type="link">
                    删除
                  </Button>
                </Popconfirm>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <div v-else class="flex h-full flex-col gap-3 p-3">
            <div class="min-h-0 flex-1 overflow-auto">
              <Spin :spinning="cardLoading">
                <Empty
                  v-if="!cardLoading && cardRows.length === 0"
                  description="暂无文档，请上传或调整筛选条件"
                />
                <div
                  v-else
                  class="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-3 2xl:grid-cols-4"
                >
                  <Card
                    v-for="record in cardRows"
                    :key="record.id"
                    class="group relative overflow-hidden"
                    size="small"
                    :class="
                      selectedKeys.includes(String(record.id))
                        ? 'border-primary'
                        : ''
                    "
                  >
                    <!-- 按文件类型着色的角落光晕：悬停时放大，纯装饰，不参与交互与读屏 -->
                    <span
                      aria-hidden="true"
                      class="pointer-events-none absolute -top-12 -right-12 size-32 rounded-full transition-transform duration-500 group-hover:scale-150 motion-reduce:transition-none"
                      :class="documentFileTypeMeta(record.fileSuffix).surface"
                    ></span>
                    <span
                      aria-hidden="true"
                      class="pointer-events-none absolute -top-5 -right-5 size-16 rounded-full transition-transform delay-75 duration-500 group-hover:scale-125 motion-reduce:transition-none"
                      :class="documentFileTypeMeta(record.fileSuffix).surface"
                    ></span>
                    <div class="relative z-10">
                      <div class="flex items-start gap-2">
                        <Checkbox
                          :checked="selectedKeys.includes(String(record.id))"
                          @update:checked="
                            (checked) =>
                              setCardSelected(
                                String(record.id),
                                Boolean(checked),
                              )
                          "
                        />
                        <div class="min-w-0 flex-1">
                          <div
                            class="truncate font-medium"
                            :title="record.name"
                          >
                            {{ record.name }}
                          </div>
                          <div
                            class="mt-1 flex min-w-0 items-center gap-1.5 text-xs"
                          >
                            <span
                              class="text-muted-foreground shrink-0 font-mono font-medium uppercase"
                            >
                              {{
                                documentFileTypeMeta(record.fileSuffix).label
                              }}
                            </span>
                            <span
                              class="text-muted-foreground truncate"
                              :title="record.code"
                            >
                              {{ record.code }}
                            </span>
                          </div>
                        </div>
                        <DocumentFileBadge :file-suffix="record.fileSuffix" />
                      </div>
                      <div
                        class="mt-3 flex flex-wrap items-center gap-2 text-xs"
                      >
                        <Tag :color="documentStatusTag(record.status).color">
                          {{ documentStatusTag(record.status).label }}
                        </Tag>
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
                        class="text-muted-foreground mt-3 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs"
                      >
                        <span>大小：{{ formatFileSize(record.fileSize) }}</span>
                        <span
                          >所有者：{{
                            record.ownerName || record.ownerId
                          }}</span
                        >
                        <span>更新：{{ formatTime(record.updateTime) }}</span>
                      </div>
                      <div class="mt-3 border-t pt-2">
                        <DocumentCardActions
                          v-bind="cardPermissions"
                          :record="record"
                          @download="handleDownload"
                          @edit="openEdit"
                          @knowledge="openCardKnowledgeImport"
                          @permission="openPermission"
                          @preview="openPreview"
                          @remove="handleRemove"
                          @share="openCardShare"
                          @status="handleStatusAction"
                        />
                      </div>
                    </div>
                  </Card>
                </div>
              </Spin>
            </div>

            <div v-if="cardRows.length > 0" class="flex shrink-0 justify-end">
              <Space>
                <Button :disabled="cardPage.pageNum <= 1" @click="previousPage">
                  上一页
                </Button>
                <span class="text-sm">
                  {{ cardPage.pageNum }} /
                  {{
                    Math.max(1, Math.ceil(cardPage.total / cardPage.pageSize))
                  }}
                </span>
                <Button
                  :disabled="
                    cardPage.pageNum * cardPage.pageSize >= cardPage.total
                  "
                  @click="nextPage"
                >
                  下一页
                </Button>
              </Space>
            </div>
          </div>
        </div>
      </div>
    </Spin>

    <DocumentEditModal @reload="refresh" />
    <DocumentMoveModal @reload="refresh" />
    <DocumentShareModal />
    <DocumentPreviewModal />
    <DocumentKnowledgeModal @reload="refresh" />
    <PermissionModal @reload="refresh" />
  </Page>
</template>

<style scoped>
/* 让搜索栏左侧工具区占满剩余宽度，便于批量操作按钮做单行溢出收纳 */
:deep(.search-toolbar) {
  flex: 1 1 0%;
  min-width: 0;
  flex-wrap: nowrap;
}
</style>
