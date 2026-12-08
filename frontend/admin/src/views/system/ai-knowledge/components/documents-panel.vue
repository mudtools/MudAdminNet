<script setup lang="ts">
import type {
  AiKnowledgeDocument,
  AiKnowledgeWorkspace,
} from '@/api/ai/knowledge/model';
import type { ID, PageQuery } from '@/api/common';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { computed, h, ref, useTemplateRef, watch } from 'vue';

import {
  aiKnowledgeBatchRemove,
  aiKnowledgeBatchReprocess,
  aiKnowledgeDocumentExport,
  aiKnowledgeDocuments,
  aiKnowledgeDownload,
  aiKnowledgeLimits,
  aiKnowledgeRemoveDocument,
  aiKnowledgeReprocess,
  aiKnowledgeUpload,
} from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { downloadFileFromBlob } from '@/utils/download';
import {
  ClearOutlined,
  DeleteOutlined,
  DownloadOutlined,
  EyeOutlined,
  PlusOutlined,
  RedoOutlined,
  SyncOutlined,
  ThunderboltOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  message,
  Modal,
  Popconfirm,
  Space,
  Tag,
  Tooltip,
  Upload,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import {
  canDownloadOriginal,
  documentSourceOf,
  documentStageOf,
  formatSize,
  pickReprocessableDocuments,
} from '../helpers';
import KnowledgeChunksDrawer from '../knowledge-chunks-drawer.vue';
import { useDocumentUpload } from '../use-document-upload';
import DocumentPickerModal from './document-picker-modal.vue';
import DocumentsSearchForm from './documents-search.vue';

defineOptions({ name: 'AiKnowledgeDocumentsPanel' });

const props = defineProps<{
  knowledge: AiKnowledgeWorkspace;
  knowledgeId: string;
  /** 摘要计数变化时自增，驱动当前页刷新 */
  refreshToken: number;
}>();

const emit = defineEmits<{ changed: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();

/** 知识库启停：停用后上传/导入由后端拒绝，前端同步禁用入口 */
const knowledgeEnabled = computed(() => props.knowledge.status === '0');

const canUpload = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:upload']) &&
    props.knowledge.canEditDocuments,
);
const canRead = computed(
  () => hasAccessByCodes(['ai:knowledge:read']) && props.knowledge.canRead,
);
const canReprocess = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:reprocess']) &&
    props.knowledge.canEditDocuments,
);
const canRemoveDocument = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:remove']) &&
    props.knowledge.canEditDocuments,
);
const canExportDocuments = computed(() =>
  hasAccessByCodes(['ai:knowledge:document:list']),
);

/**
 * 文档中心导入入口：`hasAccessByCodes` 是「任一命中」语义，因此三个权限码必须分别判断再取与，
 * 否则只有 `document:list` 的用户也会看到可点按钮，点开提交才 403（E10）。
 * 权限口径：加文档到库（`ai:knowledge:document:upload`）+ 读文档列表（`document:list`）
 * + 批量导入端点（`document:document:edit`）+ 目标库编辑位 + 库启用。
 */
const canImportFromCenter = computed(
  () =>
    knowledgeEnabled.value &&
    props.knowledge.canEditDocuments &&
    hasAccessByCodes(['ai:knowledge:document:upload']) &&
    hasAccessByCodes(['document:list']) &&
    hasAccessByCodes(['document:document:edit']),
);

const importDisabledReason = computed(() => {
  if (!knowledgeEnabled.value) {
    return t('pages.system.aiKnowledge.knowledgeDisabledTip');
  }
  if (canImportFromCenter.value) {
    return '';
  }
  return t('pages.system.aiKnowledge.importNoPermission');
});

const PAGE_SIZE_OPTIONS = [20, 50, 100];
/** 当前查询是否带筛选条件（决定空态展示「无匹配」还是「未上传」） */
const filtersActive = ref(false);

/**
 * 筛选由系统统一搜索组件承载（关键词 + 处理阶段，H-1：筛选不进 URL）；
 * 条件变化回到第 1 页，翻页/刷新只同步表单值。
 */
const searchFormRef = ref<InstanceType<typeof DocumentsSearchForm>>();

/** 阶段 → 后端筛选参数（单一维度，避免三个下拉语义重叠） */
function stageParams(stage?: string): Partial<PageQuery> & {
  onlyFailed?: boolean;
  status?: AiKnowledgeDocument['status'];
} {
  switch (stage) {
    case 'failed': {
      return { status: 'Failed' };
    }
    case 'onlyFailed': {
      return { onlyFailed: true };
    }
    case 'pending': {
      return { status: 'Pending' };
    }
    case 'processing': {
      return { status: 'Processing' };
    }
    case 'ready': {
      return { status: 'Ready' };
    }
    default: {
      return {};
    }
  }
}

const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 44, fixed: 'left' },
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    title: 'pages.system.aiKnowledge.columnFile',
    field: 'fileName',
    minWidth: 260,
    slots: { default: 'fileName' },
  },
  {
    title: 'pages.system.aiKnowledge.columnSource',
    field: 'sourceDocumentId',
    width: 110,
    slots: { default: 'source' },
  },
  {
    title: 'pages.system.aiKnowledge.columnStage',
    field: 'status',
    width: 140,
    slots: { default: 'stage' },
  },
  {
    title: 'pages.system.aiKnowledge.columnChunk',
    field: 'chunkCount',
    width: 90,
  },
  {
    title: 'pages.system.aiKnowledge.columnSize',
    field: 'fileSize',
    width: 100,
    slots: { default: 'fileSize' },
  },
  {
    title: 'pages.system.aiKnowledge.columnIndexedAt',
    field: 'indexedAt',
    width: 170,
    slots: { default: 'indexedAt' },
  },
  {
    title: 'pages.system.aiKnowledge.columnRetry',
    field: 'attempts',
    width: 80,
    slots: { default: 'attempts' },
  },
  {
    title: 'pages.common.action',
    field: 'action',
    fixed: 'right',
    // 五个操作都带图标，留出足够宽度避免换行挤压
    width: 400,
    resizable: false,
    slots: { default: 'action' },
  },
];

const tableRef =
  useTemplateRef<VxeGridInstance<AiKnowledgeDocument>>('tableRef');

const gridOptions = withDefaultVxeGridOptions<AiKnowledgeDocument>({
  checkboxConfig: { highlight: true, reserve: false },
  columns,
  height: 'auto',
  id: `system-ai-knowledge-documents-${props.knowledgeId}`,
  keepSource: true,
  pagerConfig: { pageSize: 20, pageSizes: PAGE_SIZE_OPTIONS },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = (await resolveQueryFormValues(
          searchFormRef,
          formValues,
        )) as { keyword?: string; stage?: string };
        filtersActive.value = Boolean(
          values.keyword?.trim() || (values.stage && values.stage !== 'all'),
        );
        return await aiKnowledgeDocuments(props.knowledgeId, {
          pageNum: page.currentPage,
          pageSize: page.pageSize,
          keyword: values.keyword?.trim() || undefined,
          ...stageParams(values.stage),
        });
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
});

/** 查询完成后以表格勾选状态为准，避免刷新后批量按钮作用于旧行 */
function syncSelectedRows() {
  selectedRows.value = (tableRef.value?.getCheckboxRecords() ??
    []) as AiKnowledgeDocument[];
}

const { query: commitQuery, reload: commitReload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncSelectedRows,
);

/** 当前页刷新（保留页码，用于摘要变化/操作后） */
function refresh() {
  void commitQuery();
}

/** 条件变化：回到第 1 页 */
function reload() {
  selectedRows.value = [];
  void commitReload();
}

function handleSearchSubmit(data: Record<string, any>) {
  selectedRows.value = [];
  void commitReload(data);
}

watch(
  () => props.refreshToken,
  () => refresh(),
);

function clearFilter() {
  searchFormRef.value?.resetFields?.();
  reload();
}

// —— 上传队列 ——

const limits = ref<null | {
  allowedExtensions: string[];
  maxDocumentBytes: number;
}>(null);
/** 上传限制拉取失败时提示"将由服务端校验"，避免用户传完才被拒 */
const limitsFailed = ref(false);
void aiKnowledgeLimits()
  .then((value) => {
    limits.value = value;
    limitsFailed.value = false;
  })
  .catch(() => {
    limits.value = null;
    limitsFailed.value = true;
  });

const {
  clear,
  enqueue,
  results,
  retry,
  succeededCount,
  totalCount,
  uploading,
} = useDocumentUpload({
  confirmDuplicate: async (file) => {
    // 跨页查重：仅比对当前页会漏掉其它页的同名同大小文件，改为按文件名查询后再比对大小。
    let duplicated = false;
    try {
      const resp = await aiKnowledgeDocuments(props.knowledgeId, {
        keyword: file.name,
        pageNum: 1,
        pageSize: 200,
      });
      duplicated = (resp?.rows ?? []).some(
        (row) => row.fileName === file.name && row.fileSize === file.size,
      );
    } catch {
      // 查重失败不阻断上传：退化为当前页比对。
      const tableData = tableRef.value?.getTableData?.().tableData ?? [];
      duplicated = tableData.some(
        (row) => row.fileName === file.name && row.fileSize === file.size,
      );
    }
    if (!duplicated) {
      return true;
    }
    return await new Promise<boolean>((resolve) => {
      Modal.confirm({
        content: t('pages.system.aiKnowledge.duplicateUploadTip'),
        onCancel: () => resolve(false),
        onOk: () => resolve(true),
        title: t('pages.system.aiKnowledge.uploadDocument'),
      });
    });
  },
  message,
  onSettled: async () => {
    refresh();
    emit('changed');
  },
  t,
  upload: (file) => aiKnowledgeUpload(props.knowledgeId, file),
});

/** 上传按钮禁用：上传中或知识库已停用（停用库由后端拒绝，前端提前告知原因） */
const uploadDisabled = computed(
  () => uploading.value || !knowledgeEnabled.value,
);
const uploadDisabledReason = computed(() =>
  knowledgeEnabled.value
    ? ''
    : t('pages.system.aiKnowledge.knowledgeDisabledTip'),
);

function beforeUpload(file: File) {
  const current = limits.value;
  if (!current) {
    return true;
  }
  const extension = `.${file.name.split('.').pop()?.toLowerCase() ?? ''}`;
  if (!current.allowedExtensions.includes(extension)) {
    message.error(
      t('pages.system.aiKnowledge.fileTypeUnsupported', {
        types: current.allowedExtensions.join('、'),
      }),
    );
    return false;
  }
  if (file.size > current.maxDocumentBytes) {
    const maxMb = (current.maxDocumentBytes / 1024 / 1024).toFixed(1);
    message.error(t('pages.system.aiKnowledge.fileTooLarge', { size: maxMb }));
    return false;
  }
  return true;
}

function handleUpload(options: { file: Blob | string }) {
  if (options.file instanceof Blob) {
    void enqueue(options.file as File);
  }
}

/** 当前筛选条件；导出与列表共用，空值不下发 */
function currentFilters() {
  const values = (searchFormRef.value?.getValues() ?? {}) as {
    keyword?: string;
    stage?: string;
  };
  return {
    keyword: values.keyword?.trim() || undefined,
    ...stageParams(values.stage),
  };
}

const exportingDocuments = ref(false);

async function handleExportDocuments() {
  exportingDocuments.value = true;
  try {
    const blob = await aiKnowledgeDocumentExport(
      props.knowledgeId,
      currentFilters(),
    );
    downloadFileFromBlob({
      fileName: t('pages.system.aiKnowledge.exportFileName', {
        name: props.knowledge.name,
      }),
      source: blob,
    });
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.exportDocumentsFailed'),
    );
  } finally {
    exportingDocuments.value = false;
  }
}

// —— 行操作 ——

const chunksOpen = ref(false);
const chunksDocumentId = ref<ID | null>(null);
const chunksFileName = ref('');

/** 文档中心选择器开合（入口在工具栏与空态两处） */
const pickerOpen = ref(false);

function openPicker() {
  if (!canImportFromCenter.value) {
    return;
  }
  pickerOpen.value = true;
}

/** 导入提交后回第 1 页（新行按 CreateTime DESC 落在首位）并通知父级更新摘要计数 */
function handlePickerChanged() {
  reload();
  emit('changed');
}

/** 引用定位只需要 id + 文件名，不依赖当前页列表（分页后仍可用） */
function openChunks(document: { fileName: string; id: ID }) {
  chunksDocumentId.value = document.id;
  chunksFileName.value = document.fileName;
  chunksOpen.value = true;
}

async function handleDownload(document: AiKnowledgeDocument) {
  try {
    const blob = await aiKnowledgeDownload(props.knowledgeId, document.id);
    downloadFileFromBlob({ fileName: document.fileName, source: blob });
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.downloadFailed'),
    );
  }
}

async function handleReprocess(
  document: AiKnowledgeDocument,
  enhancedOcr = false,
) {
  try {
    await aiKnowledgeReprocess(props.knowledgeId, document.id, enhancedOcr);
    message.success(
      t(
        enhancedOcr
          ? 'pages.system.aiKnowledge.enhancedReprocessSubmitted'
          : 'pages.system.aiKnowledge.reprocessSubmitted',
      ),
    );
    refresh();
    emit('changed');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.reprocessFailed'),
    );
  }
}

/** 页码清单按中文顿号展示（后端以逗号分隔） */
function pageListText(pages?: null | string) {
  return (pages ?? '').split(',').filter(Boolean).join('、');
}

async function handleRemove(document: AiKnowledgeDocument) {
  try {
    await aiKnowledgeRemoveDocument(props.knowledgeId, document.id);
    message.success(t('pages.system.aiKnowledge.removedMessage'));
    refresh();
    emit('changed');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.removeFailed'),
    );
  }
}

// —— 批量操作 ——

const selectedRows = ref<AiKnowledgeDocument[]>([]);

function handleSelectionChange(payload: { records: AiKnowledgeDocument[] }) {
  selectedRows.value = payload.records;
}

/** 翻页时清空勾选（`reserve=false` 下表格本身也会清，这里保证批量按钮不会带出上一页的行） */
function handlePageChange() {
  selectedRows.value = [];
}

/** 批量重索引只对「可召回 / 解析失败」行生效，其余忽略并提示 */
const reprocessables = computed(() =>
  pickReprocessableDocuments(selectedRows.value),
);

function showBatchResult(
  succeeded: number,
  failures: { documentId: ID; reason: string }[],
) {
  const summary = t('pages.system.aiKnowledge.batchResult', {
    failed: failures.length,
    succeeded,
  });
  if (failures.length === 0) {
    message.success(summary);
    return;
  }
  Modal.warning({
    // 弹窗正文不解析换行，用分号连成一行，避免明细挤在一起
    content: failures
      .map((failure) => `${failure.documentId}：${failure.reason}`)
      .join('；'),
    title: summary,
  });
}

function handleBatchReprocess() {
  const targets = reprocessables.value;
  const ignored = selectedRows.value.length - targets.length;
  if (ignored > 0) {
    message.info(
      t('pages.system.aiKnowledge.batchIgnored', { count: ignored }),
    );
  }
  if (targets.length === 0) {
    return;
  }
  // 与单条重新索引一致：批量重索引前二次确认，避免误触重置大量分段。
  Modal.confirm({
    content: t('pages.system.aiKnowledge.batchReprocessConfirm'),
    onOk: async () => {
      try {
        const result = await aiKnowledgeBatchReprocess(
          props.knowledgeId,
          targets.map((row) => row.id),
        );
        showBatchResult(result.succeeded, result.failures ?? []);
        refresh();
        emit('changed');
      } catch (caught) {
        message.error(
          caught instanceof Error
            ? caught.message
            : t('pages.system.aiKnowledge.batchReprocessFailed'),
        );
      }
    },
    title: t('pages.system.aiKnowledge.batchReprocess'),
  });
}

function handleBatchRemove() {
  const targets = selectedRows.value;
  if (targets.length === 0) {
    return;
  }
  Modal.confirm({
    content: t('pages.system.aiKnowledge.batchRemoveConfirm', {
      count: targets.length,
    }),
    onOk: async () => {
      try {
        const result = await aiKnowledgeBatchRemove(
          props.knowledgeId,
          targets.map((row) => row.id),
        );
        showBatchResult(result.succeeded, result.failures ?? []);
        reload();
        emit('changed');
      } catch (caught) {
        message.error(
          caught instanceof Error
            ? caught.message
            : t('pages.system.aiKnowledge.batchRemoveFailed'),
        );
      }
    },
    title: t('pages.system.aiKnowledge.batchRemove'),
  });
}

function stageOf(document: AiKnowledgeDocument) {
  return documentStageOf(document.status, document.vectorSyncStatus);
}

function stageLabel(document: AiKnowledgeDocument) {
  return t(`pages.system.aiKnowledge.${stageOf(document).key}`);
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <Alert
      v-if="limitsFailed"
      :message="$t('pages.system.aiKnowledge.limitsUnavailable')"
      show-icon
      type="warning"
    />
    <DocumentsSearchForm
      ref="searchFormRef"
      @reset="reload"
      @submit="handleSearchSubmit"
    >
      <template #toolbar>
        <Tooltip v-if="canUpload" :title="uploadDisabledReason">
          <span>
            <Upload
              :accept="limits?.allowedExtensions.join(',') ?? ''"
              :before-upload="beforeUpload"
              :custom-request="handleUpload"
              :disabled="uploadDisabled"
              :show-upload-list="false"
              multiple
            >
              <Button
                :icon="h(UploadOutlined)"
                :loading="uploading"
                type="primary"
              >
                {{ $t('pages.system.aiKnowledge.uploadDocument') }}
              </Button>
            </Upload>
          </span>
        </Tooltip>
        <Tooltip :title="importDisabledReason">
          <span>
            <Button
              :disabled="!canImportFromCenter"
              :icon="h(PlusOutlined)"
              @click="openPicker"
            >
              {{ $t('pages.system.aiKnowledge.importFromDocumentCenter') }}
            </Button>
          </span>
        </Tooltip>
        <Button
          v-if="canExportDocuments"
          :icon="h(DownloadOutlined)"
          :loading="exportingDocuments"
          @click="handleExportDocuments"
        >
          {{ $t('pages.system.aiKnowledge.exportDocuments') }}
        </Button>
        <Button
          :disabled="selectedRows.length === 0 || !canReprocess"
          :icon="h(SyncOutlined)"
          @click="handleBatchReprocess"
        >
          {{ $t('pages.system.aiKnowledge.batchReprocess') }}
        </Button>
        <Button
          v-access:code="['ai:knowledge:document:remove']"
          danger
          :disabled="selectedRows.length === 0 || !canRemoveDocument"
          :icon="h(DeleteOutlined)"
          @click="handleBatchRemove"
        >
          {{ $t('pages.system.aiKnowledge.batchRemove') }}
        </Button>
      </template>
    </DocumentsSearchForm>

    <div
      v-if="totalCount > 0"
      class="bg-muted/30 space-y-1 rounded-lg px-3 py-2"
    >
      <div class="flex items-center justify-between gap-2">
        <div class="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs">
          <span class="font-medium">
            {{ $t('pages.system.aiKnowledge.uploadQueueTitle') }}
          </span>
          <span class="text-muted-foreground">
            {{
              $t('pages.system.aiKnowledge.uploadQueueTotal', {
                count: totalCount,
              })
            }}
          </span>
          <span class="text-emerald-600">
            {{
              $t('pages.system.aiKnowledge.uploadQueueSucceeded', {
                count: succeededCount,
              })
            }}
          </span>
          <span v-if="results.length > 0" class="text-red-500">
            {{
              $t('pages.system.aiKnowledge.uploadQueueFailed', {
                count: results.length,
              })
            }}
          </span>
        </div>
        <Button size="small" type="link" @click="clear">
          {{ $t('pages.system.aiKnowledge.clearRecords') }}
        </Button>
      </div>
      <div
        v-for="(task, index) in results"
        :key="`${task.name}-${index}`"
        class="flex items-center justify-between gap-2 text-xs"
      >
        <span class="min-w-0 flex-1 truncate">{{ task.name }}</span>
        <span class="min-w-0 flex-1 truncate text-red-500">{{
          task.error
        }}</span>
        <Button
          :icon="h(RedoOutlined)"
          size="small"
          type="link"
          @click="retry(index)"
        >
          {{ $t('pages.system.aiKnowledge.retry') }}
        </Button>
      </div>
    </div>

    <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
      <VxeGrid
        ref="tableRef"
        v-bind="gridOptions"
        class="pt-0 pb-2"
        @checkbox-all="handleSelectionChange"
        @checkbox-change="handleSelectionChange"
        @page-change="handlePageChange"
      >
        <template #toolbar-left>
          <div class="flex items-center gap-2">
            <span class="text-[16px] font-medium">
              {{ $t('pages.system.aiKnowledge.documentsListTitle') }}
            </span>
            <span
              v-if="selectedRows.length > 0"
              class="text-muted-foreground text-xs"
            >
              {{
                $t('pages.system.aiKnowledge.batchSelected', {
                  count: selectedRows.length,
                })
              }}
            </span>
          </div>
        </template>
        <template #fileName="{ row }">
          <div class="min-w-0">
            <div class="truncate font-medium" :title="row.fileName">
              {{ row.fileName }}
            </div>
            <div class="text-muted-foreground text-xs">
              {{
                $t('pages.system.aiKnowledge.generationLabel', {
                  generation: row.indexGeneration,
                })
              }}
            </div>
            <div class="text-muted-foreground truncate font-mono text-xs">
              {{ row.code }}
            </div>
            <div
              v-if="row.ocrApplied || row.unreadablePages"
              class="flex flex-wrap items-center gap-1"
            >
              <Tooltip
                v-if="row.ocrApplied && row.ocrPages"
                :title="
                  $t('pages.system.aiKnowledge.ocrPagesTip', {
                    pages: pageListText(row.ocrPages),
                  })
                "
              >
                <Tag color="purple">
                  {{
                    $t('pages.system.aiKnowledge.ocrBadge', {
                      count: pageListText(row.ocrPages).split('、').length,
                    })
                  }}
                </Tag>
              </Tooltip>
              <Tooltip
                v-if="row.unreadablePages"
                :title="
                  $t('pages.system.aiKnowledge.ocrUnreadableTip', {
                    pages: pageListText(row.unreadablePages),
                  })
                "
              >
                <Tag color="orange">
                  {{
                    $t('pages.system.aiKnowledge.ocrUnreadableBadge', {
                      count: pageListText(row.unreadablePages).split('、')
                        .length,
                    })
                  }}
                </Tag>
              </Tooltip>
            </div>
            <Tooltip
              v-if="row.lastError || row.vectorSyncError"
              :title="row.lastError || row.vectorSyncError"
            >
              <div class="truncate text-xs text-red-500">
                {{ row.lastError || row.vectorSyncError }}
              </div>
            </Tooltip>
            <Tooltip v-if="row.enhanceNote" :title="row.enhanceNote">
              <div class="truncate text-xs text-amber-500">
                {{ row.enhanceNote }}
              </div>
            </Tooltip>
            <Tooltip v-if="row.metaFieldsJson" :title="row.metaFieldsJson">
              <div class="text-muted-foreground truncate text-xs">
                {{
                  $t('pages.system.aiKnowledge.metaFieldsLabel', {
                    fields: row.metaFieldsJson,
                  })
                }}
              </div>
            </Tooltip>
          </div>
        </template>
        <template #stage="{ row }">
          <Tag :color="stageOf(row).color">{{ stageLabel(row) }}</Tag>
        </template>
        <template #source="{ row }">
          <Tooltip
            v-if="documentSourceOf(row).documentId"
            :title="
              $t('pages.system.aiKnowledge.sourceDocumentTip', {
                id: documentSourceOf(row).documentId,
              })
            "
          >
            <Tag color="blue">
              {{ $t('pages.system.aiKnowledge.sourceDocumentCenter') }}
            </Tag>
          </Tooltip>
          <Tag v-else>{{ $t('pages.system.aiKnowledge.sourceDirect') }}</Tag>
        </template>
        <template #fileSize="{ row }">{{ formatSize(row.fileSize) }}</template>
        <template #indexedAt="{ row }">{{
          formatTime(row.indexedAt)
        }}</template>
        <template #attempts="{ row }">
          {{ row.attempts > 0 ? row.attempts : '-' }}
        </template>
        <template #action="{ row }">
          <Space size="small">
            <Button
              v-if="canRead && row.status === 'Ready'"
              :icon="h(EyeOutlined)"
              size="small"
              type="link"
              @click="openChunks(row)"
            >
              {{ $t('pages.system.aiKnowledge.viewChunks') }}
            </Button>
            <Button
              v-if="canRead && canDownloadOriginal(row)"
              :icon="h(DownloadOutlined)"
              size="small"
              type="link"
              @click="handleDownload(row)"
            >
              {{ $t('pages.common.download') }}
            </Button>
            <Popconfirm
              v-if="
                canReprocess &&
                (row.status === 'Ready' || row.status === 'Failed')
              "
              :title="$t('pages.system.aiKnowledge.reprocessConfirm')"
              @confirm="handleReprocess(row)"
            >
              <Button :icon="h(SyncOutlined)" size="small" type="link">
                {{ $t('pages.system.aiKnowledge.reprocessAction') }}
              </Button>
            </Popconfirm>
            <Popconfirm
              v-if="
                canReprocess &&
                (row.status === 'Ready' || row.status === 'Failed')
              "
              :title="$t('pages.system.aiKnowledge.enhancedReprocessConfirm')"
              @confirm="handleReprocess(row, true)"
            >
              <Button :icon="h(ThunderboltOutlined)" size="small" type="link">
                {{ $t('pages.system.aiKnowledge.enhancedReprocessAction') }}
              </Button>
            </Popconfirm>
            <Popconfirm
              v-if="canRemoveDocument"
              :title="$t('pages.system.aiKnowledge.removeDocConfirm')"
              @confirm="handleRemove(row)"
            >
              <Button danger :icon="h(DeleteOutlined)" size="small" type="link">
                {{ $t('pages.common.delete') }}
              </Button>
            </Popconfirm>
          </Space>
        </template>
        <template #empty>
          <div class="flex flex-col items-center gap-2 py-8">
            <template v-if="filtersActive">
              <span class="text-muted-foreground text-sm">
                {{ $t('pages.system.aiKnowledge.documentsFilterEmpty') }}
              </span>
              <Button
                :icon="h(ClearOutlined)"
                size="small"
                @click="clearFilter"
              >
                {{ $t('pages.system.aiKnowledge.clearFilter') }}
              </Button>
            </template>
            <template v-else>
              <span class="text-muted-foreground text-sm">
                {{ $t('pages.system.aiKnowledge.documentsEmptyAction') }}
              </span>
              <Tooltip v-if="canUpload" :title="uploadDisabledReason">
                <span>
                  <Upload
                    :accept="limits?.allowedExtensions.join(',') ?? ''"
                    :before-upload="beforeUpload"
                    :custom-request="handleUpload"
                    :disabled="uploadDisabled"
                    :show-upload-list="false"
                    multiple
                  >
                    <Button
                      :icon="h(UploadOutlined)"
                      :loading="uploading"
                      size="small"
                      type="primary"
                    >
                      {{ $t('pages.system.aiKnowledge.uploadDocument') }}
                    </Button>
                  </Upload>
                </span>
              </Tooltip>
              <Tooltip :title="importDisabledReason">
                <span>
                  <Button
                    :disabled="!canImportFromCenter"
                    :icon="h(PlusOutlined)"
                    size="small"
                    @click="openPicker"
                  >
                    {{
                      $t(
                        'pages.system.aiKnowledge.importFromDocumentCenterEmpty',
                      )
                    }}
                  </Button>
                </span>
              </Tooltip>
            </template>
          </div>
        </template>
      </VxeGrid>
    </div>

    <KnowledgeChunksDrawer
      v-model:open="chunksOpen"
      :document-id="chunksDocumentId"
      :file-name="chunksFileName"
      :knowledge-id="knowledgeId"
    />

    <DocumentPickerModal
      v-model:open="pickerOpen"
      :knowledge-id="knowledgeId"
      @changed="handlePickerChanged"
    />
  </div>
</template>
