<script setup lang="ts">
import type {
  AiKnowledgeDocument,
  AiKnowledgeOcrMode,
  AiKnowledgeWorkspace,
} from '@/api/ai/knowledge/model';
import type { ID, PageQuery } from '@/api/common';
import type { MenuProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { computed, h, ref, useTemplateRef, watch } from 'vue';

import {
  aiKnowledgeBatchRemove,
  aiKnowledgeBatchReprocess,
  aiKnowledgeCancelIndex,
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
  MoreOutlined,
  PlusOutlined,
  RedoOutlined,
  StopOutlined,
  SyncOutlined,
  ThunderboltOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Dropdown,
  message,
  Modal,
  Progress,
  Select,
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
    case 'cancelled': {
      return { status: 'Cancelled' };
    }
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

/**
 * 列宽按「文件列吃剩余空间、其余列只占内容宽度」分配：
 * 各列宽度合计约 1070px，窄屏下浏览器不会按比例压缩所有列（旧配置合计 ~1450px，
 * 会被等比压缩到文件列只剩一百多像素、「重试」表头被右侧固定列盖住）。
 * 新增「文档编号」列后仍要守住这个预算：重试次数并入处理阶段单元格，索引时间改为两行。
 */
const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 40, fixed: 'left', resizable: false },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 44,
    align: 'center',
    resizable: false,
  },
  {
    title: 'pages.system.aiKnowledge.columnDocumentCode',
    field: 'code',
    // 文档编号 21 位定长，按等宽字体 12px 完整展示（约 151px + 单元格内边距）
    width: 176,
    align: 'left',
    slots: { default: 'code' },
  },
  {
    title: 'pages.system.aiKnowledge.columnFile',
    field: 'fileName',
    // 唯一弹性列：文件名是主信息，宽度不足时优先保证这里
    minWidth: 200,
    align: 'left',
    slots: { default: 'fileName' },
  },
  {
    title: 'pages.system.aiKnowledge.columnSource',
    field: 'sourceDocumentId',
    width: 84,
    slots: { default: 'source' },
  },
  {
    title: 'pages.system.aiKnowledge.columnStage',
    field: 'status',
    width: 108,
    slots: { default: 'stage' },
  },
  {
    title: 'pages.system.aiKnowledge.columnChunk',
    field: 'chunkCount',
    width: 64,
    align: 'right',
    headerAlign: 'center',
  },
  {
    title: 'pages.system.aiKnowledge.columnSize',
    field: 'fileSize',
    width: 68,
    align: 'right',
    headerAlign: 'center',
    slots: { default: 'fileSize' },
  },
  {
    title: 'pages.system.aiKnowledge.columnIndexedAt',
    field: 'indexedAt',
    // 日期与时间分两行，单列只需 104px（整行时间戳需要 150px 以上）
    width: 104,
    slots: { default: 'indexedAt' },
  },
  {
    title: 'pages.common.action',
    field: 'action',
    fixed: 'right',
    // 常驻只有「查看分段」+「更多」，次级操作收进下拉，避免固定列长期占据 400px 空白
    width: 176,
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

/**
 * 本次上传的解析档位：初始化取库级默认，可在上传前临时覆盖；
 * 库级默认变化（表单保存后刷新摘要）时跟随重置，避免残留旧库的档位。
 */
const uploadOcrMode = ref<AiKnowledgeOcrMode>(props.knowledge.defaultOcrMode);
watch(
  () => props.knowledge.defaultOcrMode,
  (mode) => {
    uploadOcrMode.value = mode;
  },
);
const uploadOcrModeOptions = computed(() => [
  { value: 'Basic', label: t('pages.system.aiKnowledge.ocrModeBasic') },
  { value: 'Enhanced', label: t('pages.system.aiKnowledge.ocrModeEnhanced') },
  { value: 'Vision', label: t('pages.system.aiKnowledge.ocrModeVision') },
]);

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
  upload: (file) =>
    aiKnowledgeUpload(props.knowledgeId, file, uploadOcrMode.value),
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
  ocrMode?: AiKnowledgeOcrMode,
) {
  try {
    await aiKnowledgeReprocess(props.knowledgeId, document.id, ocrMode);
    const submittedKey =
      ocrMode === 'Vision'
        ? 'pages.system.aiKnowledge.visionReprocessSubmitted'
        : ocrMode === 'Enhanced'
          ? 'pages.system.aiKnowledge.enhancedReprocessSubmitted'
          : ocrMode === 'Basic'
            ? 'pages.system.aiKnowledge.basicReprocessSubmitted'
            : 'pages.system.aiKnowledge.reprocessSubmitted';
    message.success(t(submittedKey));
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

/** 解析档位展示名：缺省按库级默认（Enhanced）渲染，避免旧数据留空时显示空白 */
function ocrModeLabel(mode?: null | string) {
  if (mode === 'Vision') {
    return t('pages.system.aiKnowledge.ocrModeVision');
  }
  return mode === 'Basic'
    ? t('pages.system.aiKnowledge.ocrModeBasic')
    : t('pages.system.aiKnowledge.ocrModeEnhanced');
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

/** 取消入口：待处理/处理中且尚未请求取消（处理中已打标即「取消中」，不再重复提供） */
function canStartCancel(document: AiKnowledgeDocument) {
  return (
    !document.cancelRequested &&
    (document.status === 'Pending' || document.status === 'Processing')
  );
}

async function handleCancelIndex(document: AiKnowledgeDocument) {
  try {
    await aiKnowledgeCancelIndex(props.knowledgeId, document.id);
    message.success(t('pages.system.aiKnowledge.cancelIndexSubmitted'));
    refresh();
    emit('changed');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.cancelIndexFailed'),
    );
  }
}

/**
 * 行内次级操作收进「更多」下拉：常驻列只保留「查看分段」，
 * 否则五个文字按钮需要近 400px，会把文件列挤到只剩一百多像素。
 */
function rowActionItems(
  document: AiKnowledgeDocument,
): NonNullable<MenuProps['items']> {
  const items: NonNullable<MenuProps['items']> = [];
  if (canRead.value && canDownloadOriginal(document)) {
    items.push({
      icon: h(DownloadOutlined),
      key: 'download',
      label: t('pages.common.download'),
    });
  }
  if (canReprocess.value && canStartCancel(document)) {
    items.push({
      icon: h(StopOutlined),
      key: 'cancel',
      label: t('pages.system.aiKnowledge.cancelIndexAction'),
    });
  }
  if (
    canReprocess.value &&
    (document.status === 'Ready' ||
      document.status === 'Failed' ||
      document.status === 'Cancelled')
  ) {
    items.push({
      icon: h(SyncOutlined),
      key: 'reprocess',
      label: t('pages.system.aiKnowledge.reprocessAction'),
    });
    items.push({
      icon: h(ThunderboltOutlined),
      key: 'basicReprocess',
      label: t('pages.system.aiKnowledge.basicReprocessAction'),
    });
    items.push({
      icon: h(ThunderboltOutlined),
      key: 'enhancedReprocess',
      label: t('pages.system.aiKnowledge.enhancedReprocessAction'),
    });
    items.push({
      icon: h(ThunderboltOutlined),
      key: 'visionReprocess',
      label: t('pages.system.aiKnowledge.visionReprocessAction'),
    });
  }
  if (canRemoveDocument.value) {
    items.push({
      danger: true,
      icon: h(DeleteOutlined),
      key: 'remove',
      label: t('pages.common.delete'),
    });
  }
  return items;
}

/** 下拉动作分发：重新索引/删除仍需二次确认，避免误触重置全部分段 */
function handleRowAction(key: string, document: AiKnowledgeDocument) {
  if (key === 'download') {
    void handleDownload(document);
    return;
  }
  if (key === 'reprocess') {
    Modal.confirm({
      title: t('pages.system.aiKnowledge.reprocessConfirm'),
      onOk: () => handleReprocess(document),
    });
    return;
  }
  if (key === 'cancel') {
    Modal.confirm({
      title: t('pages.system.aiKnowledge.cancelIndexConfirm'),
      onOk: () => handleCancelIndex(document),
    });
    return;
  }
  if (key === 'basicReprocess') {
    Modal.confirm({
      title: t('pages.system.aiKnowledge.basicReprocessConfirm'),
      onOk: () => handleReprocess(document, 'Basic'),
    });
    return;
  }
  if (key === 'enhancedReprocess') {
    Modal.confirm({
      title: t('pages.system.aiKnowledge.enhancedReprocessConfirm'),
      onOk: () => handleReprocess(document, 'Enhanced'),
    });
    return;
  }
  if (key === 'visionReprocess') {
    Modal.confirm({
      title: t('pages.system.aiKnowledge.visionReprocessConfirm'),
      onOk: () => handleReprocess(document, 'Vision'),
    });
    return;
  }
  if (key === 'remove') {
    Modal.confirm({
      okType: 'danger',
      title: t('pages.system.aiKnowledge.removeDocConfirm'),
      onOk: () => handleRemove(document),
    });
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
  return documentStageOf(
    document.status,
    document.vectorSyncStatus,
    document.cancelRequested,
  );
}

/** 进度条只在索引推进期展示：处理中（未请求取消）或本地就绪但向量仍在同步 */
function showStageProgress(document: AiKnowledgeDocument) {
  if (document.status === 'Processing') {
    return !document.cancelRequested;
  }
  return document.status === 'Ready' && document.vectorSyncStatus === 'Syncing';
}

function stageLabel(document: AiKnowledgeDocument) {
  return t(`pages.system.aiKnowledge.${stageOf(document).key}`);
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

/** 索引时间拆成「日期 / 时刻」两行，窄列也能完整展示 */
function dateTimeParts(value?: null | string) {
  const [date, time] = formatTime(value).split(' ');
  return { date, time: time ?? '' };
}

/** 文档错误文案：解析失败与向量同步失败共用一个展示位 */
function documentError(document: AiKnowledgeDocument) {
  return document.lastError || document.vectorSyncError || '';
}

/**
 * 文件名悬停补充信息。
 * 表格开启 `showOverflow` 后行高固定，文件列只能容纳「文件名 + 一行副信息」，
 * 增强说明与元数据这类长文本统一收进悬停提示，避免第三行被行底裁掉。
 */
function fileNameTip(document: AiKnowledgeDocument) {
  return [
    document.fileName,
    `${document.code} · ${t('pages.system.aiKnowledge.generationLabel', {
      generation: document.indexGeneration,
    })}`,
    document.enhanceNote,
    document.metaFieldsJson
      ? t('pages.system.aiKnowledge.metaFieldsLabel', {
          fields: document.metaFieldsJson,
        })
      : '',
  ]
    .filter(Boolean)
    .join('\n');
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
        <Tooltip
          v-if="canUpload"
          :title="$t('pages.system.aiKnowledge.uploadOcrModeTip')"
        >
          <Select
            v-model:value="uploadOcrMode"
            :disabled="uploadDisabled"
            :options="uploadOcrModeOptions"
            class="w-24"
          />
        </Tooltip>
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
          <!--
            行高由表格 `showOverflow` 固定，单元格只能占两行：
            第一行文件名，第二行「失败原因 / 代次 + OCR 标记」。
            文档编号已单独成列；增强说明、元数据等长文本收进悬停提示，避免第三行被行底裁掉。
          -->
          <div class="flex min-w-0 flex-col gap-0.5 leading-tight">
            <div class="truncate font-medium" :title="fileNameTip(row)">
              {{ row.fileName }}
            </div>
            <div class="flex min-w-0 items-center gap-1.5 text-xs">
              <Tooltip v-if="documentError(row)" :title="documentError(row)">
                <span class="min-w-0 truncate text-red-500">
                  {{ documentError(row) }}
                </span>
              </Tooltip>
              <span v-else class="text-muted-foreground min-w-0 truncate">
                {{
                  $t('pages.system.aiKnowledge.generationLabel', {
                    generation: row.indexGeneration,
                  })
                }}
              </span>
              <Tooltip
                :title="
                  $t('pages.system.aiKnowledge.ocrModeTip', {
                    mode: ocrModeLabel(row.ocrMode),
                  })
                "
              >
                <span class="text-muted-foreground shrink-0 text-[11px]">
                  {{ ocrModeLabel(row.ocrMode) }}
                </span>
              </Tooltip>
              <Tooltip
                v-if="row.ocrApplied && row.ocrPages"
                :title="
                  $t('pages.system.aiKnowledge.ocrPagesTip', {
                    pages: pageListText(row.ocrPages),
                  })
                "
              >
                <span class="shrink-0 text-[11px] text-purple-600">
                  {{
                    $t('pages.system.aiKnowledge.ocrBadge', {
                      count: pageListText(row.ocrPages).split('、').length,
                    })
                  }}
                </span>
              </Tooltip>
              <Tooltip
                v-if="row.unreadablePages"
                :title="
                  $t('pages.system.aiKnowledge.ocrUnreadableTip', {
                    pages: pageListText(row.unreadablePages),
                  })
                "
              >
                <span class="shrink-0 text-[11px] text-orange-500">
                  {{
                    $t('pages.system.aiKnowledge.ocrUnreadableBadge', {
                      count: pageListText(row.unreadablePages).split('、')
                        .length,
                    })
                  }}
                </span>
              </Tooltip>
            </div>
          </div>
        </template>
        <template #stage="{ row }">
          <div class="flex min-w-0 flex-col gap-0.5">
            <span class="inline-flex items-center gap-1">
              <Tag :color="stageOf(row).color">{{ stageLabel(row) }}</Tag>
              <!-- 重试次数只在非 0 时出现，避免单独占一列（表格宽度预算紧张） -->
              <Tooltip
                v-if="row.attempts > 0"
                :title="
                  $t('pages.system.aiKnowledge.stageAttemptsTip', {
                    count: row.attempts,
                  })
                "
              >
                <span class="text-muted-foreground text-[11px]">
                  ×{{ row.attempts }}
                </span>
              </Tooltip>
            </span>
            <!-- 索引进度来自阶段边界写库 + 5 秒轮询，仅展示用途 -->
            <Tooltip
              v-if="showStageProgress(row)"
              :title="
                $t('pages.system.aiKnowledge.stageProgressTip', {
                  percent: row.indexProgress,
                })
              "
            >
              <Progress
                :percent="row.indexProgress"
                :show-info="false"
                class="!m-0"
                size="small"
              />
            </Tooltip>
          </div>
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
        <template #code="{ row }">
          <div class="truncate font-mono text-xs" :title="row.code">
            {{ row.code }}
          </div>
        </template>
        <template #fileSize="{ row }">{{ formatSize(row.fileSize) }}</template>
        <template #indexedAt="{ row }">
          <div v-if="row.indexedAt" class="flex flex-col leading-tight">
            <span>{{ dateTimeParts(row.indexedAt).date }}</span>
            <span class="text-muted-foreground text-[11px]">
              {{ dateTimeParts(row.indexedAt).time }}
            </span>
          </div>
          <span v-else class="text-muted-foreground">-</span>
        </template>
        <template #action="{ row }">
          <Space :size="2">
            <Button
              v-if="canRead && row.status === 'Ready'"
              :icon="h(EyeOutlined)"
              size="small"
              type="link"
              @click="openChunks(row)"
            >
              {{ $t('pages.system.aiKnowledge.viewChunks') }}
            </Button>
            <Dropdown
              v-if="rowActionItems(row).length > 0"
              :menu="{
                items: rowActionItems(row),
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
