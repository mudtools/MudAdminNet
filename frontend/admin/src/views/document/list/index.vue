<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentItem,
  DocumentStatus,
  DocumentTag,
} from '@/api/document/model';
import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps,
} from 'vxe-table';

import {
  computed,
  nextTick,
  onMounted,
  reactive,
  ref,
  useTemplateRef,
  watch,
} from 'vue';

import { aiKnowledgeList } from '@/api/ai/knowledge';
import {
  documentArchive,
  documentBatchDownload,
  documentBatchMove,
  documentCategoryTree,
  documentDownload,
  documentKnowledgeImport,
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
  documentStatusTag,
  errorMessage,
  formatFileSize,
} from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  Card,
  Checkbox,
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
  Tag,
  TreeSelect,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import PermissionModal from '../permission/permission-modal.vue';
import DocumentSearch from './document-search.vue';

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

const knowledgeOpen = ref(false);
const knowledgeLoading = ref(false);
const knowledgeSaving = ref(false);
const knowledgeDocuments = ref<DocumentItem[]>([]);
const knowledgeOptions = ref<
  Array<{ disabled: boolean; label: string; value: string }>
>([]);
const knowledgeIds = ref<string[]>([]);

const hasSelection = computed(() => selectedKeys.value.length > 0);
const categoryOptions = computed(() => categorySelectOptions(categories.value));
const tagOptions = computed(() =>
  tags.value.map((tag) => ({ label: tag.name, value: String(tag.id) })),
);

const knowledgeStatusMeta: Record<string, { color: string; label: string }> = {
  Pending: { color: 'default', label: '待索引' },
  Processing: { color: 'processing', label: '索引中' },
  Ready: { color: 'success', label: '已索引' },
  Failed: { color: 'error', label: '索引失败' },
};

function knowledgeStatusLabel(status: string) {
  return knowledgeStatusMeta[status]?.label ?? status;
}

const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 45, align: 'center', resizable: false },
  {
    field: 'name',
    title: '文档名称',
    minWidth: 240,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'categoryName', title: '分类', width: 130 },
  {
    field: 'tags',
    title: '标签',
    width: 180,
    slots: { default: 'tags' },
  },
  {
    field: 'knowledgeImports',
    title: '知识库',
    width: 180,
    slots: { default: 'knowledge' },
  },
  {
    field: 'status',
    title: '状态',
    width: 100,
    slots: { default: 'status' },
    resizable: false,
  },
  {
    field: 'fileSize',
    title: '大小',
    width: 100,
    slots: { default: 'fileSize' },
    resizable: false,
  },
  {
    field: 'ownerName',
    title: '所有者',
    width: 120,
    slots: { default: 'ownerName' },
  },
  {
    field: 'updateTime',
    title: '更新时间',
    width: 170,
    slots: { default: 'updateTime' },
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
  formMode.value = 'upload';
  editing.value = null;
  selectedFile.value = null;
  formData.categoryId =
    values.categoryId && values.categoryId !== 'ALL'
      ? values.categoryId
      : categories.value[0]?.id || '';
  formData.name = '';
  formData.tagIds = Array.isArray(values.tagIds) ? [...values.tagIds] : [];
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
    cardPage.pageNum = 1;
    await refresh();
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
    await refresh();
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
  openShare(getSelectedRows());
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
    await refresh();
  } catch (caught) {
    message.error(errorMessage(caught, '文档状态更新失败'));
  }
}

function openPermission(record: DocumentItem) {
  permissionDocument.value = record;
  permissionOpen.value = true;
}

async function openKnowledgeImport(documents: DocumentItem[]) {
  if (documents.length === 0) {
    return;
  }
  knowledgeDocuments.value = documents;
  knowledgeIds.value = [];
  knowledgeOpen.value = true;
  knowledgeLoading.value = true;
  try {
    const result = await aiKnowledgeList({ pageNum: 1, pageSize: 200 });
    knowledgeOptions.value = (result?.rows ?? []).map((item) => ({
      disabled: item.status !== '0',
      label: item.status === '0' ? item.name : `${item.name}（已禁用）`,
      value: String(item.id),
    }));
  } catch (caught) {
    knowledgeOptions.value = [];
    message.error(errorMessage(caught, '知识库选项加载失败'));
  } finally {
    knowledgeLoading.value = false;
  }
}

async function handleKnowledgeImport() {
  if (knowledgeIds.value.length === 0) {
    message.error('请选择要导入的知识库');
    return;
  }
  knowledgeSaving.value = true;
  try {
    const results = await Promise.allSettled(
      knowledgeDocuments.value.map((document) =>
        documentKnowledgeImport(document.id, {
          knowledgeIds: knowledgeIds.value,
        }),
      ),
    );
    const successCount = results.filter(
      (item) => item.status === 'fulfilled',
    ).length;
    const failedCount = results.length - successCount;
    if (failedCount === 0) {
      message.success(`已提交 ${successCount} 个文档的知识库导入`);
    } else {
      message.error(`成功 ${successCount} 个，失败 ${failedCount} 个`);
    }
    knowledgeOpen.value = false;
    await refresh();
  } finally {
    knowledgeSaving.value = false;
  }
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
            <Space wrap>
              <Button v-if="canUpload" type="primary" @click="openUpload">
                上传文档
              </Button>
              <Button
                v-if="canAddCategory"
                @click="$router.push('/document/category')"
              >
                新建分类
              </Button>
              <span class="bg-border mx-1 h-5 w-px" />
              <Popconfirm
                title="确认将选中文档移入回收站？"
                @confirm="handleBatchRemove"
              >
                <Button danger :disabled="!hasSelection || !canRemove">
                  批量删除
                </Button>
              </Popconfirm>
              <Button
                :disabled="!hasSelection || !canDownload"
                :loading="batchDownloading"
                @click="handleBatchDownload"
              >
                批量下载
              </Button>
              <Button
                :disabled="!hasSelection || !canShare"
                @click="openBatchShare"
              >
                批量分享
              </Button>
              <Button :disabled="!hasSelection || !canEdit" @click="openMove">
                批量转移
              </Button>
              <span class="text-muted-foreground text-xs">
                已选 {{ selectedKeys.length }} 项
              </span>
              <Segmented
                v-model:value="viewMode"
                :options="[
                  { label: '卡片', value: 'card' },
                  { label: '列表', value: 'table' },
                ]"
              />
            </Space>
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

          <div v-else class="h-full overflow-auto p-3">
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
                  size="small"
                  :class="
                    selectedKeys.includes(String(record.id))
                      ? 'border-primary'
                      : ''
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
                    <Tag :color="documentStatusTag(record.status).color">
                      {{ documentStatusTag(record.status).label }}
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
                    <span
                      >所有者：{{ record.ownerName || record.ownerId }}</span
                    >
                    <span class="col-span-2">
                      更新：{{ formatTime(record.updateTime) }}
                    </span>
                  </div>
                  <div class="mt-3 flex flex-wrap gap-1 border-t pt-2">
                    <Button
                      v-if="canPreview"
                      size="small"
                      type="link"
                      @click="previewDocument = record"
                    >
                      预览
                    </Button>
                    <Button
                      v-if="canDownload"
                      size="small"
                      type="link"
                      @click="handleDownload(record)"
                    >
                      下载
                    </Button>
                    <Button
                      v-if="canEdit"
                      size="small"
                      type="link"
                      @click="openEdit(record)"
                    >
                      编辑
                    </Button>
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
                    >
                      分享
                    </Button>
                    <Button
                      v-if="canSetPermission"
                      size="small"
                      type="link"
                      @click="openPermission(record)"
                    >
                      权限
                    </Button>
                    <Button
                      v-if="canEdit"
                      size="small"
                      type="link"
                      @click="openKnowledgeImport([record])"
                    >
                      导入知识库
                    </Button>
                    <Popconfirm
                      title="确认将文档移入回收站？"
                      @confirm="handleRemove(record)"
                    >
                      <Button v-if="canRemove" danger size="small" type="link">
                        删除
                      </Button>
                    </Popconfirm>
                  </div>
                </Card>
              </div>

              <div v-if="cardRows.length > 0" class="mt-3 flex justify-end">
                <Space>
                  <Button
                    :disabled="cardPage.pageNum <= 1"
                    @click="previousPage"
                  >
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
            </Spin>
          </div>
        </div>
      </div>
    </Spin>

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
          <Input v-model:value="formData.name" allow-clear :maxlength="255" />
        </div>
        <div>
          <div class="mb-1 text-sm">分类</div>
          <TreeSelect
            v-model:value="formData.categoryId"
            class="w-full"
            placeholder="请选择分类"
            :tree-data="categoryOptions"
            tree-default-expand-all
          />
        </div>
        <div>
          <div class="mb-1 text-sm">标签</div>
          <Select
            v-model:value="formData.tagIds"
            allow-clear
            class="w-full"
            mode="multiple"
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
        placeholder="请选择目标分类"
        :tree-data="categoryOptions"
        tree-default-expand-all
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
            class="w-full"
            :max="365"
            :min="1"
          />
        </div>
        <div>
          <div class="mb-1 text-sm">最大访问次数</div>
          <InputNumber
            v-model:value="shareForm.maxVisit"
            class="w-full"
            :min="1"
            placeholder="不限制"
          />
        </div>
        <div>
          <div class="mb-1 text-sm">提取码</div>
          <Input
            v-model:value="shareForm.password"
            allow-clear
            :maxlength="50"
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

    <Modal
      :confirm-loading="knowledgeSaving"
      :open="knowledgeOpen"
      title="导入知识库"
      width="520px"
      @cancel="knowledgeOpen = false"
      @ok="handleKnowledgeImport"
    >
      <div class="flex flex-col gap-4">
        <div class="text-muted-foreground text-xs">
          仅登记 OSS
          引用，不复制文件字节；导入后由知识库侧异步索引，可在列表“知识库”列查看状态。
        </div>
        <div>
          <div class="mb-1 text-sm">目标知识库</div>
          <Select
            v-model:value="knowledgeIds"
            class="w-full"
            mode="multiple"
            :loading="knowledgeLoading"
            :options="knowledgeOptions"
            option-filter-prop="label"
            placeholder="请选择知识库"
            show-search
          />
        </div>
      </div>
    </Modal>

    <PermissionModal
      v-model:open="permissionOpen"
      :document="permissionDocument"
      @saved="refresh"
    />
  </Page>
</template>
