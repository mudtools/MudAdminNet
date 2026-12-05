<script setup lang="ts">
import type {
  AllowedDocumentAction,
  DocumentItem,
  DocumentPolicy,
  DocumentStatus,
  DocumentTag,
} from '@/api/document/model';
import type { MenuProps } from 'antdv-next';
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
  documentDownload,
  documentList,
  documentPolicy,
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
  documentDownloadName,
  documentFileTypeMeta,
  documentStatusTag,
  errorMessage,
  formatFileSize,
} from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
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
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Card,
  Checkbox,
  Dropdown,
  Empty,
  message,
  Modal,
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

defineOptions({ name: 'DocumentList' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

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
const { categories, load: loadCategoryTree } = useDocumentCategories();
const tags = ref<DocumentTag[]>([]);
const lookupWarning = ref('');
const selectedMap = ref<Map<string, DocumentItem>>(new Map());
const viewMode = ref<'card' | 'table'>('card');
const cardRows = ref<DocumentItem[]>([]);
const cardLoading = ref(false);
const tableLoading = ref(false);
const cardPage = reactive({ pageNum: 1, pageSize: 12, total: 0 });
const policy = ref<DocumentPolicy>();

const batchDownloading = ref(false);

const selectedKeys = computed(() => [...selectedMap.value.keys()]);
const hasSelection = computed(() => selectedMap.value.size > 0);
const batchLimit = computed(() => policy.value?.batchOperationMaxCount ?? 50);
const batchDownloadMaxBytes = computed(
  () => Number(policy.value?.batchDownloadMaxBytes) || 0,
);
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

const batchActionDisabled = computed(() => ({
  download: !hasSelection.value || !canDownload,
  move: !hasSelection.value || !canEdit,
  remove: !hasSelection.value || !canRemove,
  share: !hasSelection.value || !canShare,
}));

/** 批量操作统一收进「批量操作」下拉，避免工具栏在窄屏下被裁切 */
const batchMenuItems = computed<MenuProps['items']>(() => [
  {
    danger: true,
    disabled: batchActionDisabled.value.remove,
    icon: h(DeleteOutlined),
    key: 'remove',
    label: t('pages.document.list.batchRemove'),
  },
  {
    disabled: batchActionDisabled.value.download,
    icon: h(DownloadOutlined),
    key: 'download',
    label: t('pages.document.list.batchDownload'),
  },
  {
    disabled: batchActionDisabled.value.share,
    icon: h(ShareAltOutlined),
    key: 'share',
    label: t('pages.document.list.batchShare'),
  },
  {
    disabled: batchActionDisabled.value.move,
    icon: h(SwapOutlined),
    key: 'move',
    label: t('pages.document.list.batchMove'),
  },
]);

/** 后端逐行返回的动作集合；缺失时回退为功能码判断，避免旧数据直接禁用全部操作。 */
function isAllowed(record: DocumentItem, action: AllowedDocumentAction) {
  return record.allowedActions?.includes(action) ?? true;
}

function ensureBatchWithinLimit(mode: 'default' | 'download' = 'default') {
  if (selectedKeys.value.length > batchLimit.value) {
    message.warning(
      t('pages.document.list.batchLimitExceeded', { count: batchLimit.value }),
    );
    return false;
  }
  if (mode === 'download' && batchDownloadMaxBytes.value > 0) {
    const totalSize = getSelectedRows().reduce(
      (sum, row) => sum + (Number(row.fileSize) || 0),
      0,
    );
    if (totalSize > batchDownloadMaxBytes.value) {
      message.warning(
        t('pages.document.list.batchDownloadSizeExceeded', {
          size: formatFileSize(batchDownloadMaxBytes.value),
        }),
      );
      return false;
    }
  }
  return true;
}

function handleBatchAction(key: string) {
  if (key === 'remove') {
    if (batchActionDisabled.value.remove || !ensureBatchWithinLimit()) {
      return;
    }
    Modal.confirm({
      title: t('pages.document.list.confirmBatchRemove'),
      okType: 'danger',
      onOk: () => handleBatchRemove(),
    });
    return;
  }
  if (key === 'download') {
    if (
      batchActionDisabled.value.download ||
      !ensureBatchWithinLimit('download')
    ) {
      return;
    }
    void handleBatchDownload();
    return;
  }
  if (key === 'share') {
    if (batchActionDisabled.value.share || !ensureBatchWithinLimit()) {
      return;
    }
    openBatchShare();
    return;
  }
  if (key === 'move') {
    if (batchActionDisabled.value.move || !ensureBatchWithinLimit()) {
      return;
    }
    openMove();
  }
}

/** 行内次级操作收进「更多」下拉，保证操作列不被裁切 */
function getRowActionItems(
  record: DocumentItem,
): NonNullable<MenuProps['items']> {
  const items: NonNullable<MenuProps['items']> = [];
  const canChangeStatus =
    record.status === 'Published'
      ? canArchive && isAllowed(record, 'archive')
      : canPublish && isAllowed(record, 'publish');
  if (canChangeStatus) {
    items.push({
      key: 'status',
      label:
        record.status === 'Draft'
          ? t('pages.document.list.publish')
          : record.status === 'Archived'
            ? t('pages.document.list.republish')
            : t('pages.document.list.archive'),
    });
  }
  if (canShare && isAllowed(record, 'share')) {
    items.push({ key: 'share', label: t('pages.document.list.share') });
  }
  if (canSetPermission && isAllowed(record, 'grant')) {
    items.push({
      key: 'permission',
      label: t('pages.document.list.permission'),
    });
  }
  if (canEdit && isAllowed(record, 'edit')) {
    items.push({
      key: 'knowledge',
      label: t('pages.document.list.knowledgeImport'),
    });
  }
  if (canRemove && isAllowed(record, 'delete')) {
    items.push({
      danger: true,
      key: 'remove',
      label: t('pages.common.delete'),
    });
  }
  return items;
}

function handleRowAction(key: string, record: DocumentItem) {
  if (key === 'status') {
    void handleStatusAction(record);
    return;
  }
  if (key === 'share') {
    openShare([record]);
    return;
  }
  if (key === 'permission') {
    openPermission(record);
    return;
  }
  if (key === 'knowledge') {
    openKnowledgeImport([record]);
    return;
  }
  if (key === 'remove') {
    Modal.confirm({
      title: t('pages.document.list.confirmRemove'),
      okType: 'danger',
      onOk: () => handleRemove(record),
    });
  }
}

const knowledgeStatusMeta: Record<string, { color: string }> = {
  Pending: { color: 'default' },
  Processing: { color: 'processing' },
  Ready: { color: 'success' },
  Failed: { color: 'error' },
};

const knowledgeStatusKeys: Record<string, string> = {
  Pending: 'pages.document.list.knowledgePending',
  Processing: 'pages.document.list.knowledgeProcessing',
  Ready: 'pages.document.list.knowledgeReady',
  Failed: 'pages.document.list.knowledgeFailed',
};

function knowledgeStatusLabel(status: string) {
  const key = knowledgeStatusKeys[status];
  return key ? t(key) : status;
}

const documentStatusKeys: Record<string, string> = {
  Archived: 'pages.document.list.statusArchived',
  Draft: 'pages.document.list.statusDraft',
  Published: 'pages.document.list.statusPublished',
};

function documentStatusLabel(status: string) {
  const key = documentStatusKeys[status];
  return key ? t(key) : documentStatusTag(status).label;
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

const tableRef = useTemplateRef<VxeGridInstance<DocumentItem>>('tableRef');
const gridEvents: VxeGridListeners = {
  checkboxAll: (params: { records?: DocumentItem[] }) => {
    const pageRows = (tableRef.value?.getData() ?? []) as DocumentItem[];
    const checked = new Set(
      (params.records ?? []).map((row) => String(row.id)),
    );
    for (const row of pageRows) {
      setSelected(row, checked.has(String(row.id)));
    }
  },
  checkboxChange: (params: { checked?: boolean; row?: DocumentItem }) => {
    if (params.row) {
      setSelected(params.row, Boolean(params.checked));
    }
  },
};

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  () => void nextTick(syncCheckboxFromSelection),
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
    loadCategoryTree(),
    documentTagList({ pageNum: 1, pageSize: 100 }),
  ]);
  const [, tagResult] = results;
  if (tagResult.status === 'fulfilled') {
    tags.value = tagResult.value.rows ?? [];
  }
  const failed = results.find((item) => item.status === 'rejected');
  lookupWarning.value = failed ? t('pages.document.list.lookupWarning') : '';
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
    if (cardRows.value.length === 0 && cardPage.pageNum > 1) {
      cardPage.pageNum -= 1;
      await loadCards();
    }
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.list.loadFailed')));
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
  selectedMap.value = new Map();
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
}

function getSelectedRows() {
  return [...selectedMap.value.values()];
}

function setSelected(record: DocumentItem, checked: boolean) {
  const key = String(record.id);
  const next = new Map(selectedMap.value);
  if (checked) {
    next.set(key, record);
  } else {
    next.delete(key);
  }
  selectedMap.value = next;
}

function syncCheckboxFromSelection() {
  const table = tableRef.value;
  if (!table) {
    return;
  }
  for (const row of (table.getData() ?? []) as DocumentItem[]) {
    table.setCheckboxRow(row, selectedMap.value.has(String(row.id)));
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
    const row = cardRows.value.find((item) => String(item.id) === String(id));
    if (row) {
      setSelected(row, true);
    }
    return;
  }
  const next = new Map(selectedMap.value);
  next.delete(String(id));
  selectedMap.value = next;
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
  documentPreviewModalApi.setData({
    canDownload: canDownload && isAllowed(record, 'download'),
    document: record,
  });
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
    message.error(
      errorMessage(caught, t('pages.document.list.downloadFailed')),
    );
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
    message.error(
      errorMessage(caught, t('pages.document.list.batchDownloadFailed')),
    );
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
    message.success(
      t('pages.document.list.batchRemoveSuccess', {
        count: selectedKeys.value.length,
      }),
    );
    clearSelection();
    await refresh();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.list.batchRemoveFailed')),
    );
  }
}

async function handleRemove(record: DocumentItem) {
  try {
    await documentRemove([record.id]);
    message.success(t('pages.document.list.removeSuccess'));
    tableRef.value?.setCheckboxRow(record, false);
    const next = new Map(selectedMap.value);
    next.delete(String(record.id));
    selectedMap.value = next;
    await refresh();
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.list.removeFailed')));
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
      message.success(t('pages.document.list.publishSuccess'));
    } else if (record.status === 'Archived') {
      await documentPublish(record.id, record.version);
      message.success(t('pages.document.list.republishSuccess'));
    } else {
      await documentArchive(record.id, record.version);
      message.success(t('pages.document.list.archiveSuccess'));
    }
    await refresh();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.list.statusUpdateFailed')),
    );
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
  void loadCards();
}

function nextPage() {
  if (cardPage.pageNum * cardPage.pageSize >= cardPage.total) {
    return;
  }
  cardPage.pageNum += 1;
  void loadCards();
}

onMounted(async () => {
  void loadLookups();
  void loadCards();
  try {
    policy.value = await documentPolicy();
  } catch {
    // 策略获取失败不阻塞列表；批量操作回退到默认上限。
  }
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
          :categories="categories"
          :tag-options="tagOptions"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <Segmented
                v-model:value="viewMode"
                class="shrink-0"
                :options="[
                  {
                    label: $t('pages.document.list.viewCard'),
                    value: 'card',
                    icon: h(AppstoreOutlined),
                  },
                  {
                    label: $t('pages.document.list.viewList'),
                    value: 'table',
                    icon: h(BarsOutlined),
                  },
                ]"
              />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Button
                v-if="canUpload"
                :icon="h(UploadOutlined)"
                type="primary"
                @click="openUpload"
              >
                {{ $t('pages.document.list.uploadDocument') }}
              </Button>
              <Button
                v-if="canAddCategory"
                :icon="h(FolderAddOutlined)"
                @click="$router.push('/document/category')"
              >
                {{ $t('pages.document.list.createCategory') }}
              </Button>
              <Dropdown
                v-if="canDownload || canShare || canEdit || canRemove"
                :menu="{
                  items: batchMenuItems,
                  onClick: (info: { key: number | string }) =>
                    handleBatchAction(String(info.key)),
                }"
                :trigger="['click']"
              >
                <Button :icon="h(MoreOutlined)" :loading="batchDownloading">
                  {{ $t('pages.document.list.batchOperations') }}
                </Button>
              </Dropdown>
              <span class="text-muted-foreground shrink-0 text-xs">
                {{
                  $t('pages.document.list.selectedCount', {
                    count: selectedKeys.length,
                  })
                }}
              </span>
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
            <Empty :description="$t('pages.document.list.noPermission')" />
          </div>
          <VxeGrid
            v-else-if="viewMode === 'table'"
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.document.list.title') }}
              </div>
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
                {{ documentStatusLabel(row.status) }}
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
                  v-if="canPreview && isAllowed(row, 'view')"
                  size="small"
                  type="link"
                  @click="openPreview(row)"
                >
                  {{ $t('pages.common.preview') }}
                </Button>
                <Button
                  v-if="canDownload && isAllowed(row, 'download')"
                  size="small"
                  type="link"
                  @click="handleDownload(row)"
                >
                  {{ $t('pages.common.download') }}
                </Button>
                <Button
                  v-if="canEdit && isAllowed(row, 'edit')"
                  size="small"
                  type="link"
                  @click="openEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </Button>
                <Dropdown
                  v-if="getRowActionItems(row).length"
                  :menu="{
                    items: getRowActionItems(row),
                    onClick: (info: { key: number | string }) =>
                      handleRowAction(String(info.key), row),
                  }"
                  :trigger="['click']"
                >
                  <Button :icon="h(MoreOutlined)" size="small" type="link">
                    {{ $t('pages.common.more') }}
                  </Button>
                </Dropdown>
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
                  :description="$t('pages.document.list.empty')"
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
                          {{ documentStatusLabel(record.status) }}
                        </Tag>
                        <Tag>
                          {{
                            record.categoryName ||
                            $t('pages.document.list.uncategorized')
                          }}
                        </Tag>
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
                          {{
                            $t('pages.document.list.knowledgeTag', {
                              name: item.knowledgeName,
                            })
                          }}
                        </Tag>
                      </div>
                      <div
                        class="text-muted-foreground mt-3 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs"
                      >
                        <span>
                          {{
                            $t('pages.document.list.sizeLabel', {
                              size: formatFileSize(record.fileSize),
                            })
                          }}
                        </span>
                        <span>
                          {{
                            $t('pages.document.list.ownerLabel', {
                              owner: record.ownerName || record.ownerId,
                            })
                          }}
                        </span>
                        <span>
                          {{
                            $t('pages.document.list.updatedLabel', {
                              time: formatTime(record.updateTime),
                            })
                          }}
                        </span>
                      </div>
                      <div class="mt-3 border-t pt-2">
                        <DocumentCardActions
                          v-bind="cardPermissions"
                          :allowed-actions="record.allowedActions"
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
                  {{ $t('pages.document.list.previousPage') }}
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
                  {{ $t('pages.document.list.nextPage') }}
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
