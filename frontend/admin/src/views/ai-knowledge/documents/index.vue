<script setup lang="ts">
import type {
  AiKnowledgeDocumentStatus,
  AiKnowledgeOcrMode,
  AiKnowledgeOpsDocument,
  AiKnowledgeOpsStatus,
  AiKnowledgeOpsSummary,
  AiKnowledgePreviewTarget,
  AiKnowledgeVectorDelete,
  AiKnowledgeVectorSyncStatus,
} from '@/api/ai/knowledge/model';

import { computed, h, onMounted, onUnmounted, reactive, ref } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiKnowledgeCancelIndex,
  aiKnowledgeCrossBatchRemove,
  aiKnowledgeCrossBatchReprocess,
  aiKnowledgeOpsDocuments,
  aiKnowledgeOpsStatus,
  aiKnowledgeOpsSummary,
  aiKnowledgeOpsVectorDeletes,
  aiKnowledgePreviewTargets,
  aiKnowledgeRemoveDocument,
  aiKnowledgeReprocess,
  aiKnowledgeResetVectorDelete,
} from '@/api/ai/knowledge';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { ReloadOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Dropdown,
  Empty,
  Input,
  message,
  Modal,
  Select,
  Spin,
  Table,
  TabPane,
  Tabs,
  Tag,
  Tooltip,
} from 'antdv-next';

import {
  documentStageOf,
  formatSize,
  isReprocessableStatus,
  ocrModeLabelKey,
} from '../utils/helpers';

defineOptions({ name: 'AiKnowledgeDocuments' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const router = useRouter();
const { hasAccessByCodes } = useAccess();

/**
 * 行级能力位（CanReprocess/CanRemove/CanReset）只反映数据权限（EditBit），
 * 不含操作权限码，因此必须与权限码取与，否则缺码用户会看到可点按钮、提交才 403。
 */
const hasReprocessAccess = hasAccessByCodes([
  'ai:knowledge:document:reprocess',
]);
const hasRemoveAccess = hasAccessByCodes(['ai:knowledge:document:remove']);

const DefaultPageSize = 20;

/** 单次批量重跑上限，与后端 AiKnowledgeBatchGuards.MaxBatchSize 对齐。 */
const MaxBatchSize = 100;

type OpsTab = 'deadLetters' | 'documents';

const activeTab = ref<OpsTab>('documents');

const loading = ref(false);
const rows = ref<AiKnowledgeOpsDocument[]>([]);
const summary = ref<AiKnowledgeOpsSummary | null>(null);
const knowledgeOptions = ref<AiKnowledgePreviewTarget[]>([]);
const selectedRowKeys = ref<string[]>([]);
const pager = reactive({
  pageNum: 1,
  pageSize: DefaultPageSize,
  total: 0,
});
const filters = reactive({
  keyword: '',
  knowledgeId: undefined as number | undefined,
  status: undefined as AiKnowledgeDocumentStatus | undefined,
  vectorSyncStatus: undefined as AiKnowledgeVectorSyncStatus | undefined,
  ocrMode: undefined as AiKnowledgeOcrMode | undefined,
  ocrFailureKind: undefined as string | undefined,
  onlyFailed: false,
  onlyUnreadable: false,
});

// —— 批量重跑（跨库）——
// 「库默认」用显式哨兵值，避免用空值表达语义（用户无法区分「未选」与「选了库默认」）。
const BatchOcrModeDefault = 'LibraryDefault';
const batchOcrMode = ref<string>(BatchOcrModeDefault);
const batchSubmitting = ref(false);
const batchResult = reactive({
  failures: [] as { documentId: string; reason: string }[],
  open: false,
  succeeded: 0,
  title: '',
});

// —— 运行期诊断（启动期配置快照，只读）——
const status = ref<AiKnowledgeOpsStatus | null>(null);
const statusOpen = ref(false);

// —— 头部手动刷新 ——
const refreshing = ref(false);

async function refreshAll() {
  refreshing.value = true;
  try {
    await Promise.all([loadSummary(), loadStatus(), loadDocuments()]);
  } finally {
    refreshing.value = false;
  }
}

interface StatusField {
  labelKey: string;
  value: string;
}

function boolLabel(
  value: boolean,
  enabledKey: string,
  disabledKey: string,
): string {
  return value
    ? t(`pages.ai.knowledge.${enabledKey}`)
    : t(`pages.ai.knowledge.${disabledKey}`);
}

const statusGroups = computed<{ fields: StatusField[]; groupKey: string }[]>(
  () => {
    const snapshot = status.value;
    if (!snapshot) {
      return [];
    }
    return [
      {
        groupKey: 'opsGroupVectorStore',
        fields: [
          { labelKey: 'opsFieldProvider', value: snapshot.provider },
          {
            labelKey: 'opsFieldHealthy',
            value: boolLabel(
              snapshot.healthy,
              'opsValueHealthy',
              'opsValueUnhealthy',
            ),
          },
          {
            labelKey: 'opsFieldCollectionPrefix',
            value: snapshot.collectionPrefix,
          },
          {
            labelKey: 'opsFieldBuiltInMaxChunks',
            value: String(snapshot.builtInMaxChunks),
          },
          {
            labelKey: 'opsFieldBuiltInRiskLevel',
            value:
              snapshot.builtInMaxChunks > 0
                ? `${snapshot.builtInRiskLevel}（${snapshot.builtInMaxDocumentChunks}/${snapshot.builtInMaxChunks}）`
                : t('pages.ai.knowledge.opsValueDisabled'),
          },
        ],
      },
      {
        groupKey: 'opsGroupOcr',
        fields: [
          {
            labelKey: 'opsFieldEngineAvailable',
            value: boolLabel(
              snapshot.engineAvailable,
              'opsValueEnabled',
              'opsValueDisabled',
            ),
          },
          {
            labelKey: 'opsFieldEngineUnavailableReason',
            value: snapshot.engineUnavailableReason || '—',
          },
          {
            labelKey: 'opsFieldVisionEnabled',
            value: boolLabel(
              snapshot.visionEnabled,
              'opsValueEnabled',
              'opsValueDisabled',
            ),
          },
          {
            labelKey: 'opsFieldPdfOcrMaxPages',
            value: String(snapshot.pdfOcrMaxPages),
          },
          {
            labelKey: 'opsFieldPdfOcrBudgetSeconds',
            value: String(snapshot.pdfOcrBudgetSeconds),
          },
          {
            labelKey: 'opsFieldVisionMaxPages',
            value: String(snapshot.visionMaxPages),
          },
          {
            labelKey: 'opsFieldVisionBudgetSeconds',
            value: String(snapshot.visionBudgetSeconds),
          },
        ],
      },
      {
        groupKey: 'opsGroupIndexing',
        fields: [
          {
            labelKey: 'opsFieldMaxDocumentBytes',
            value: formatSize(snapshot.maxDocumentBytes),
          },
          {
            labelKey: 'opsFieldMaxDocumentChars',
            value: String(snapshot.maxDocumentChars),
          },
          {
            labelKey: 'opsFieldChunkingStrategy',
            value: snapshot.chunkingStrategy,
          },
          {
            labelKey: 'opsFieldChunkTargetChars',
            value: String(snapshot.chunkTargetChars),
          },
          {
            labelKey: 'opsFieldChunkTargetTokens',
            value: String(snapshot.chunkTargetTokens),
          },
          {
            labelKey: 'opsFieldEnhanceConcurrency',
            value: String(snapshot.enhanceConcurrency),
          },
          {
            labelKey: 'opsFieldVectorSyncMaxRetries',
            value: String(snapshot.vectorSyncMaxRetries),
          },
          {
            labelKey: 'opsFieldRetrievalTimeoutSeconds',
            value: String(snapshot.retrievalTimeoutSeconds),
          },
        ],
      },
    ];
  },
);

async function loadStatus() {
  try {
    status.value = await aiKnowledgeOpsStatus();
  } catch {
    // 诊断接口异常不阻断主列表。
  }
}

// —— 死信 Tab ——
const deadLoading = ref(false);
const deadRows = ref<AiKnowledgeVectorDelete[]>([]);
const deadFilters = reactive({
  keyword: '',
  knowledgeId: undefined as number | undefined,
});
const deadPager = reactive({
  pageNum: 1,
  pageSize: DefaultPageSize,
  total: 0,
});

const statusOptions = [
  { label: 'pages.ai.knowledge.filterStagePending', value: 'Pending' },
  { label: 'pages.ai.knowledge.filterStageProcessing', value: 'Processing' },
  { label: 'pages.ai.knowledge.filterStageReady', value: 'Ready' },
  { label: 'pages.ai.knowledge.filterStageFailed', value: 'Failed' },
  { label: 'pages.ai.knowledge.filterStageCancelled', value: 'Cancelled' },
];
const vectorSyncOptions = [
  { label: 'pages.ai.knowledge.opsVectorPending', value: 'Pending' },
  { label: 'pages.ai.knowledge.opsVectorSyncing', value: 'Syncing' },
  { label: 'pages.ai.knowledge.opsVectorSynced', value: 'Synced' },
  { label: 'pages.ai.knowledge.opsVectorFailed', value: 'Failed' },
];
const ocrModeOptions = [
  { label: 'pages.ai.knowledge.ocrModeBasic', value: 'Basic' },
  { label: 'pages.ai.knowledge.ocrModeEnhanced', value: 'Enhanced' },
  { label: 'pages.ai.knowledge.ocrModeVision', value: 'Vision' },
];
// OCR 失败分类（PRD-23 §5.4）：与后端 DocumentOcrFailureKind 字符串值一一对应。
const ocrFailureKindOptions = [
  {
    label: 'pages.ai.knowledge.opsOcrFailureKindEngineUnavailable',
    value: 'EngineUnavailable',
  },
  {
    label: 'pages.ai.knowledge.opsOcrFailureKindBudgetExhausted',
    value: 'BudgetExhausted',
  },
  {
    label: 'pages.ai.knowledge.opsOcrFailureKindNoTextFound',
    value: 'NoTextFound',
  },
  {
    label: 'pages.ai.knowledge.opsOcrFailureKindUnsupported',
    value: 'Unsupported',
  },
  {
    label: 'pages.ai.knowledge.opsOcrFailureKindCorrupted',
    value: 'Corrupted',
  },
];

/** 批量重跑档位：显式列出「库默认」，哨兵值让用户能区分「未选」与「选了库默认」。 */
const batchOcrModeOptions = computed(() => [
  {
    label: t('pages.ai.knowledge.opsOcrModeDefault'),
    value: BatchOcrModeDefault,
  },
  ...ocrModeOptions.map((option) => ({
    label: t(option.label),
    value: option.value,
  })),
]);

type MetricColor = 'destructive' | 'primary' | 'success' | 'warning';

// 显式声明完整类名，避免 Tailwind 动态拼接导致样式缺失。
const METRIC_COLOR_MAP: Record<MetricColor, { bg: string; halo: string }> = {
  destructive: { bg: 'bg-destructive', halo: 'bg-destructive' },
  primary: { bg: 'bg-primary', halo: 'bg-primary' },
  success: { bg: 'bg-success', halo: 'bg-success' },
  warning: { bg: 'bg-warning', halo: 'bg-warning' },
};

interface SummaryCard {
  color: MetricColor;
  icon: string;
  key: keyof AiKnowledgeOpsSummary;
  labelKey: string;
}

const summaryCards = computed<SummaryCard[]>(() => [
  {
    color: 'primary',
    icon: 'icon-[lucide--files]',
    key: 'total',
    labelKey: 'opsCountTotal',
  },
  {
    color: 'warning',
    icon: 'icon-[lucide--clock]',
    key: 'pending',
    labelKey: 'opsCountPending',
  },
  {
    color: 'primary',
    icon: 'icon-[lucide--timer]',
    key: 'processing',
    labelKey: 'opsCountProcessing',
  },
  {
    color: 'success',
    icon: 'icon-[lucide--circle-check]',
    key: 'ready',
    labelKey: 'opsCountReady',
  },
  {
    color: 'destructive',
    icon: 'icon-[lucide--circle-x]',
    key: 'failed',
    labelKey: 'opsCountFailed',
  },
  {
    color: 'primary',
    icon: 'icon-[lucide--circle-x]',
    key: 'cancelled',
    labelKey: 'opsCountCancelled',
  },
  {
    color: 'warning',
    icon: 'icon-[lucide--database]',
    key: 'vectorPending',
    labelKey: 'opsVectorPending',
  },
  {
    color: 'primary',
    icon: 'icon-[lucide--send]',
    key: 'vectorSyncing',
    labelKey: 'opsVectorSyncing',
  },
  {
    color: 'destructive',
    icon: 'icon-[lucide--database]',
    key: 'vectorFailed',
    labelKey: 'opsVectorFailed',
  },
  {
    color: 'destructive',
    icon: 'icon-[lucide--inbox]',
    key: 'deadLettered',
    labelKey: 'opsDeadLettered',
  },
]);

function stageOf(row: AiKnowledgeOpsDocument) {
  return documentStageOf(row.status, row.vectorSyncStatus);
}

function failureReason(row: AiKnowledgeOpsDocument): null | string {
  return row.lastError || row.vectorSyncError || null;
}

function ocrFailureKindLabelKey(kind: string): null | string {
  const match = ocrFailureKindOptions.find((option) => option.value === kind);
  return match ? match.label.split('.').pop()! : null;
}

function unreadablePages(row: AiKnowledgeOpsDocument): number {
  if (!row.unreadablePages) {
    return 0;
  }
  return row.unreadablePages.split(',').filter(Boolean).length;
}

function canCancel(row: AiKnowledgeOpsDocument): boolean {
  return hasReprocessAccess && row.canReprocess && row.status === 'Processing';
}

/** 与单库列表一致：处理中/待处理交给后台，不重复提交 */
function canReprocess(row: AiKnowledgeOpsDocument): boolean {
  return (
    hasReprocessAccess && row.canReprocess && isReprocessableStatus(row.status)
  );
}

function canRemove(row: AiKnowledgeOpsDocument): boolean {
  return hasRemoveAccess && row.canRemove;
}

/** 能力位为 false 时给出「无权限」提示；权限码缺失时按钮整体禁用。 */
function permissionTip(allowed: boolean): string {
  return allowed ? '' : t('pages.ai.knowledge.opsNoPermission');
}

const reprocessMenuKeys: [key: string, mode?: AiKnowledgeOcrMode][] = [
  ['opsOcrModeDefault'],
  ['basicReprocessAction', 'Basic'],
  ['enhancedReprocessAction', 'Enhanced'],
  ['visionReprocessAction', 'Vision'],
];

function reprocessItems(row: AiKnowledgeOpsDocument) {
  return reprocessMenuKeys.map(([key, mode]) => ({
    key: `${row.id}:${mode ?? 'default'}`,
    label: t(`pages.ai.knowledge.${key}`),
  }));
}

function handleReprocessMenu(
  row: AiKnowledgeOpsDocument,
  info: { key: string },
) {
  const mode = info.key.split(':')[1];
  const ocrMode =
    mode === 'Basic' || mode === 'Enhanced' || mode === 'Vision'
      ? (mode as AiKnowledgeOcrMode)
      : undefined;
  confirmReprocess(row, ocrMode);
}

async function loadSummary() {
  try {
    summary.value = await aiKnowledgeOpsSummary();
  } catch {
    // 轮询期失败保留上一次值；仅首次加载失败才提示，避免 5s 轮询刷屏。
    if (!summary.value) {
      message.error(t('pages.ai.knowledge.opsSummaryLoadFailed'));
    }
  }
}

async function loadDocuments() {
  loading.value = true;
  try {
    const result = await aiKnowledgeOpsDocuments({
      keyword: filters.keyword.trim() || undefined,
      knowledgeId: filters.knowledgeId,
      ocrMode: filters.ocrMode,
      ocrFailureKind: filters.ocrFailureKind,
      onlyFailed: filters.onlyFailed,
      onlyUnreadable: filters.onlyUnreadable,
      pageNum: pager.pageNum,
      pageSize: pager.pageSize,
      status: filters.status,
      vectorSyncStatus: filters.vectorSyncStatus,
    });
    rows.value = result.rows ?? [];
    pager.total = Number(result.total ?? 0);
    refreshPollingState();
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.opsDocsLoadFailed'),
    );
  } finally {
    loading.value = false;
  }
}

async function loadKnowledgeOptions() {
  try {
    knowledgeOptions.value = await aiKnowledgePreviewTargets();
  } catch {
    knowledgeOptions.value = [];
  }
}

function resetFilters() {
  filters.keyword = '';
  filters.knowledgeId = undefined;
  filters.status = undefined;
  filters.vectorSyncStatus = undefined;
  filters.ocrMode = undefined;
  filters.ocrFailureKind = undefined;
  filters.onlyFailed = false;
  filters.onlyUnreadable = false;
  pager.pageNum = 1;
  void loadDocuments();
}

function handleFilterChange() {
  pager.pageNum = 1;
  void loadDocuments();
}

async function handleReprocess(
  row: AiKnowledgeOpsDocument,
  mode?: AiKnowledgeOcrMode,
) {
  if (!canReprocess(row)) {
    return;
  }
  try {
    await aiKnowledgeReprocess(String(row.knowledgeId), row.id, mode);
    message.success(t('pages.ai.knowledge.reprocessSubmitted'));
    await Promise.all([loadDocuments(), loadSummary()]);
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.opsReprocessFailed'),
    );
  }
}

function confirmReprocess(
  row: AiKnowledgeOpsDocument,
  mode?: AiKnowledgeOcrMode,
) {
  const content = mode
    ? t('pages.ai.knowledge.enhancedReprocessConfirm')
    : t('pages.ai.knowledge.reprocessConfirm');
  Modal.confirm({
    content,
    okText: t('pages.ai.knowledge.confirmModify'),
    title: t('pages.ai.knowledge.reprocessAction'),
    onOk: () => handleReprocess(row, mode),
  });
}

async function handleCancel(row: AiKnowledgeOpsDocument) {
  if (!canCancel(row)) {
    return;
  }
  try {
    await aiKnowledgeCancelIndex(String(row.knowledgeId), row.id);
    message.success(t('pages.ai.knowledge.cancelIndexSubmitted'));
    await Promise.all([loadDocuments(), loadSummary()]);
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.opsCancelFailed'),
    );
  }
}

function confirmRemove(row: AiKnowledgeOpsDocument) {
  if (!canRemove(row)) {
    return;
  }
  Modal.confirm({
    content: t('pages.ai.knowledge.removeDocConfirm'),
    okButtonProps: { danger: true },
    onOk: async () => {
      try {
        await aiKnowledgeRemoveDocument(String(row.knowledgeId), row.id);
        message.success(t('pages.ai.knowledge.removedMessage'));
        await Promise.all([loadDocuments(), loadSummary()]);
      } catch (caught) {
        message.error(
          caught instanceof Error
            ? caught.message
            : t('pages.ai.knowledge.opsRemoveFailed'),
        );
      }
    },
  });
}

function openWorkspace(row: AiKnowledgeOpsDocument) {
  router.push({
    path: '/ai-knowledge/workspace',
    query: { knowledgeId: String(row.knowledgeId) },
  });
}

function handleTableChange(pagination: {
  current?: number;
  pageSize?: number;
}) {
  const pageNum = pagination.current ?? pager.pageNum;
  const pageSize = pagination.pageSize ?? pager.pageSize;
  if (pageNum === pager.pageNum && pageSize === pager.pageSize) {
    return;
  }
  pager.pageNum = pageNum;
  pager.pageSize = pageSize;
  selectedRowKeys.value = [];
  void loadDocuments();
}

/** 单次批量上限：与后端守卫一致，超出即截断并提示。 */
function handleSelectionChange(keys: (number | string)[]) {
  const normalized = keys.map(String);
  if (normalized.length > MaxBatchSize) {
    message.warning(
      t('pages.ai.knowledge.opsBatchLimit', { max: MaxBatchSize }),
    );
    selectedRowKeys.value = normalized.slice(0, MaxBatchSize);
    return;
  }
  selectedRowKeys.value = normalized;
}

/** 仅允许勾选当前可重跑的行；不可重跑行在提交前剔除并提示。 */
const batchTargets = computed(() =>
  rows.value.filter(
    (row) =>
      selectedRowKeys.value.includes(String(row.id)) && canReprocess(row),
  ),
);

/** 跨库批量删除：仅提交具备删除能力位的行。 */
const batchRemoveTargets = computed(() =>
  rows.value.filter(
    (row) => selectedRowKeys.value.includes(String(row.id)) && canRemove(row),
  ),
);

function confirmBatchReprocess() {
  if (batchTargets.value.length === 0) {
    message.warning(t('pages.ai.knowledge.opsBatchEmpty'));
    return;
  }
  Modal.confirm({
    content: t('pages.ai.knowledge.opsBatchConfirmContent', {
      count: batchTargets.value.length,
    }),
    okText: t('pages.ai.knowledge.confirmModify'),
    title: t('pages.ai.knowledge.opsBatchConfirmTitle'),
    onOk: () => handleBatchReprocess(),
  });
}

async function handleBatchReprocess() {
  const targets = batchTargets.value;
  const ignored = selectedRowKeys.value.length - targets.length;
  if (ignored > 0) {
    message.info(t('pages.ai.knowledge.batchIgnored', { count: ignored }));
  }
  if (targets.length === 0) {
    return;
  }
  batchSubmitting.value = true;
  try {
    const result = await aiKnowledgeCrossBatchReprocess(
      targets.map((row) => row.id),
      batchOcrMode.value === BatchOcrModeDefault
        ? undefined
        : (batchOcrMode.value as AiKnowledgeOcrMode),
    );
    batchResult.succeeded = result.succeeded ?? 0;
    batchResult.failures = (result.failures ?? []).map((failure) => ({
      documentId: String(failure.documentId),
      reason: failure.reason,
    }));
    batchResult.title = t('pages.ai.knowledge.opsBatchResultTitle');
    batchResult.open = true;
    selectedRowKeys.value = [];
    await Promise.all([loadDocuments(), loadSummary()]);
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.batchReprocessFailed'),
    );
  } finally {
    batchSubmitting.value = false;
  }
}

function confirmBatchRemove() {
  if (batchRemoveTargets.value.length === 0) {
    message.warning(t('pages.ai.knowledge.opsBatchRemoveEmpty'));
    return;
  }
  Modal.confirm({
    content: t('pages.ai.knowledge.opsBatchRemoveConfirmContent', {
      count: batchRemoveTargets.value.length,
    }),
    okButtonProps: { danger: true },
    onOk: () => handleBatchRemove(),
  });
}

/** 跨库批量删除：仅提交具备删除能力位的行；不可删除行提交前剔除并提示。 */
async function handleBatchRemove() {
  const targets = batchRemoveTargets.value;
  const ignored = selectedRowKeys.value.length - targets.length;
  if (ignored > 0) {
    message.info(t('pages.ai.knowledge.batchIgnored', { count: ignored }));
  }
  if (targets.length === 0) {
    return;
  }
  batchSubmitting.value = true;
  try {
    const result = await aiKnowledgeCrossBatchRemove(
      targets.map((row) => row.id),
    );
    batchResult.succeeded = result.succeeded ?? 0;
    batchResult.failures = (result.failures ?? []).map((failure) => ({
      documentId: String(failure.documentId),
      reason: failure.reason,
    }));
    batchResult.title = t('pages.ai.knowledge.opsBatchRemoveResultTitle');
    batchResult.open = true;
    selectedRowKeys.value = [];
    await Promise.all([loadDocuments(), loadSummary()]);
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.batchRemoveFailed'),
    );
  } finally {
    batchSubmitting.value = false;
  }
}

async function loadDeadLetters() {
  deadLoading.value = true;
  try {
    const result = await aiKnowledgeOpsVectorDeletes({
      keyword: deadFilters.keyword.trim() || undefined,
      knowledgeId: deadFilters.knowledgeId,
      pageNum: deadPager.pageNum,
      pageSize: deadPager.pageSize,
    });
    deadRows.value = result.rows ?? [];
    deadPager.total = Number(result.total ?? 0);
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.opsDocsLoadFailed'),
    );
  } finally {
    deadLoading.value = false;
  }
}

function resetDeadFilters() {
  deadFilters.keyword = '';
  deadFilters.knowledgeId = undefined;
  deadPager.pageNum = 1;
  void loadDeadLetters();
}

function handleDeadTableChange(pagination: {
  current?: number;
  pageSize?: number;
}) {
  const pageNum = pagination.current ?? deadPager.pageNum;
  const pageSize = pagination.pageSize ?? deadPager.pageSize;
  if (pageNum === deadPager.pageNum && pageSize === deadPager.pageSize) {
    return;
  }
  deadPager.pageNum = pageNum;
  deadPager.pageSize = pageSize;
  void loadDeadLetters();
}

function confirmResetDeadLetter(row: AiKnowledgeVectorDelete) {
  if (!hasReprocessAccess || !row.canReset) {
    return;
  }
  Modal.confirm({
    content: t('pages.ai.knowledge.resetDeadLetterConfirm'),
    okText: t('pages.ai.knowledge.confirmModify'),
    title: t('pages.ai.knowledge.resetDeadLetterAction'),
    onOk: async () => {
      try {
        await aiKnowledgeResetVectorDelete(
          String(row.knowledgeId),
          String(row.id),
        );
        message.success(t('pages.ai.knowledge.resetDeadLetterSuccess'));
        await Promise.all([loadDeadLetters(), loadSummary()]);
      } catch (caught) {
        message.error(
          caught instanceof Error
            ? caught.message
            : t('pages.ai.knowledge.opsResetFailed'),
        );
      }
    },
  });
}

function handleTabChange(key: number | string) {
  activeTab.value = key as OpsTab;
  selectedRowKeys.value = [];
  if (activeTab.value === 'deadLetters') {
    void loadDeadLetters();
  }
}

// 存在处理中 / 同步中 / 待处理时每 5s 刷新，避免长期空轮询。
let polling: null | ReturnType<typeof setInterval> = null;

function poll() {
  // 标签页不可见时不发请求：后台标签页空转只会白白占用连接。
  if (document.visibilityState === 'hidden') {
    return;
  }
  void Promise.all([loadDocuments(), loadSummary()]);
}

function refreshPollingState() {
  const active = rows.value.some(
    (row) =>
      row.status === 'Processing' ||
      row.status === 'Pending' ||
      row.vectorSyncStatus === 'Syncing',
  );
  if (active && polling === null) {
    polling = setInterval(poll, 5_000);
  } else if (!active && polling !== null) {
    clearInterval(polling);
    polling = null;
  }
}

function handleVisibilityChange() {
  if (document.visibilityState === 'visible') {
    poll();
  }
}

onMounted(async () => {
  document.addEventListener('visibilitychange', handleVisibilityChange);
  await Promise.all([
    loadSummary(),
    loadStatus(),
    loadKnowledgeOptions(),
    loadDocuments(),
  ]);
});

onUnmounted(() => {
  document.removeEventListener('visibilitychange', handleVisibilityChange);
  if (polling !== null) {
    clearInterval(polling);
    polling = null;
  }
});

const columns = [
  {
    dataIndex: 'knowledgeName',
    key: 'knowledgeName',
    title: t('pages.ai.knowledge.columnKnowledge'),
    width: 140,
    ellipsis: true,
  },
  {
    dataIndex: 'fileName',
    key: 'fileName',
    title: t('pages.ai.knowledge.columnFile'),
    ellipsis: true,
  },
  {
    key: 'stage',
    title: t('pages.ai.knowledge.columnStage'),
    width: 150,
  },
  {
    key: 'ocr',
    title: t('pages.ai.knowledge.defaultOcrModeLabel'),
    width: 130,
  },
  {
    key: 'failure',
    title: t('pages.ai.knowledge.columnFailureReason'),
    width: 200,
    ellipsis: true,
  },
  {
    dataIndex: 'updateTime',
    key: 'updateTime',
    title: t('pages.ai.knowledge.updateTime'),
    width: 170,
  },
  {
    key: 'operations',
    title: t('pages.ai.knowledge.columnOperations'),
    width: 200,
    fixed: 'right' as const,
  },
];

const deadColumns = [
  {
    dataIndex: 'knowledgeName',
    key: 'knowledgeName',
    title: t('pages.ai.knowledge.columnKnowledge'),
    width: 160,
    ellipsis: true,
  },
  {
    dataIndex: 'fileName',
    key: 'fileName',
    title: t('pages.ai.knowledge.columnFile'),
    ellipsis: true,
  },
  {
    dataIndex: 'provider',
    key: 'provider',
    title: t('pages.ai.knowledge.columnProvider'),
    width: 140,
    ellipsis: true,
  },
  {
    dataIndex: 'failureCount',
    key: 'failureCount',
    title: t('pages.ai.knowledge.columnFailureCount'),
    width: 130,
  },
  {
    key: 'lastError',
    title: t('pages.ai.knowledge.columnFailureReason'),
    width: 240,
    ellipsis: true,
  },
  {
    dataIndex: 'deadLetteredAt',
    key: 'deadLetteredAt',
    title: t('pages.ai.knowledge.columnDeadLetteredAt'),
    width: 170,
  },
  {
    key: 'operations',
    title: t('pages.ai.knowledge.columnOperations'),
    width: 120,
    fixed: 'right' as const,
  },
];
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full min-h-0 flex-col gap-3 overflow-hidden">
      <!-- 头部：页面标题、运行期诊断入口与手动刷新 -->
      <div class="card-box relative shrink-0 overflow-hidden p-4">
        <div
          class="bg-primary/10 pointer-events-none absolute -top-16 -right-10 size-44 animate-pulse rounded-full blur-2xl"
        ></div>
        <span
          class="icon-[lucide--sparkles] text-primary/5 pointer-events-none absolute -right-2 -bottom-8 size-32"
        ></span>
        <div class="relative flex flex-wrap items-center justify-between gap-3">
          <div class="flex items-center gap-3">
            <div
              class="bg-primary flex-center size-10 shrink-0 rounded-lg text-white shadow-sm"
            >
              <span class="icon-[lucide--library] size-5"></span>
            </div>
            <div>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.knowledge.opsTitle') }}
              </div>
              <div class="text-muted-foreground mt-1 text-xs">
                {{ $t('pages.ai.knowledge.opsSubtitle') }}
              </div>
            </div>
          </div>
          <div class="flex items-center gap-2">
            <Button size="small" @click="statusOpen = !statusOpen">
              {{
                statusOpen
                  ? $t('pages.ai.knowledge.opsStatusCollapse')
                  : $t('pages.ai.knowledge.opsStatusToggle')
              }}
            </Button>
            <Button
              :icon="h(ReloadOutlined)"
              :loading="refreshing"
              size="small"
              @click="refreshAll"
            >
              {{ $t('pages.common.refresh') }}
            </Button>
          </div>
        </div>

        <Alert
          v-if="status && !status.engineAvailable"
          class="relative mt-3"
          type="warning"
          show-icon
          :message="$t('pages.ai.knowledge.opsEngineUnavailableAlert')"
        />

        <div
          v-if="statusOpen && status"
          class="border-border relative mt-3 grid gap-3 border-t pt-3 lg:grid-cols-3"
        >
          <div v-for="group in statusGroups" :key="group.groupKey">
            <div class="text-muted-foreground mb-1 text-xs font-medium">
              {{ $t(`pages.ai.knowledge.${group.groupKey}`) }}
            </div>
            <div
              v-for="field in group.fields"
              :key="field.labelKey"
              class="flex items-start justify-between gap-2 py-0.5 text-xs"
            >
              <span class="text-muted-foreground">
                {{ $t(`pages.ai.knowledge.${field.labelKey}`) }}
              </span>
              <span class="text-right break-all">{{ field.value }}</span>
            </div>
          </div>
          <div class="text-muted-foreground text-xs lg:col-span-3">
            {{ $t('pages.ai.knowledge.opsStatusRestartRequired') }}
          </div>
        </div>
      </div>

      <!-- 计数指标卡 -->
      <div class="grid shrink-0 grid-cols-2 gap-3 md:grid-cols-5">
        <div
          v-for="card in summaryCards"
          :key="card.key"
          class="card-box group hover:shadow-float relative overflow-hidden p-4 transition-all duration-300 hover:-translate-y-1"
        >
          <div
            class="pointer-events-none absolute -top-8 -right-8 size-24 rounded-full opacity-10 transition-transform duration-500 group-hover:scale-150"
            :class="METRIC_COLOR_MAP[card.color].halo"
          ></div>
          <div class="relative flex items-start justify-between gap-2">
            <div class="min-w-0 flex-1">
              <p class="text-muted-foreground truncate text-xs">
                {{ $t(`pages.ai.knowledge.${card.labelKey}`) }}
              </p>
              <div class="mt-1.5 text-xl font-bold tabular-nums">
                {{ summary?.[card.key] ?? 0 }}
              </div>
            </div>
            <div
              class="flex-center size-9 shrink-0 rounded-lg text-white shadow-sm transition-transform duration-300 group-hover:scale-110 group-hover:-rotate-6"
              :class="METRIC_COLOR_MAP[card.color].bg"
            >
              <span class="size-4" :class="card.icon"></span>
            </div>
          </div>
        </div>
      </div>

      <!-- 文档队列 / 向量删除死信 -->
      <div class="card-box flex min-h-0 flex-1 flex-col overflow-hidden p-3">
        <Tabs
          v-model:active-key="activeTab"
          class="h-full min-h-0"
          :classes="{
            body: 'h-full min-h-0',
            content: 'h-full min-h-0',
          }"
          @change="handleTabChange"
        >
          <TabPane
            key="documents"
            :tab="$t('pages.ai.knowledge.opsTabDocuments')"
          >
            <div class="flex h-full min-h-0 flex-col gap-3">
              <div class="flex shrink-0 flex-wrap items-center gap-2">
                <Input
                  v-model:value="filters.keyword"
                  allow-clear
                  class="w-56"
                  :placeholder="$t('pages.ai.knowledge.opsFilterKeyword')"
                  @press-enter="handleFilterChange"
                />
                <Select
                  v-model:value="filters.knowledgeId"
                  allow-clear
                  class="w-48"
                  :placeholder="$t('pages.ai.knowledge.filterKnowledgeAll')"
                  :options="
                    knowledgeOptions.map((item) => ({
                      label: item.name,
                      value: Number(item.id),
                    }))
                  "
                  show-search
                  option-filter-prop="label"
                  @change="handleFilterChange"
                />
                <Select
                  v-model:value="filters.status"
                  allow-clear
                  class="w-36"
                  :placeholder="$t('pages.ai.knowledge.filterStageAll')"
                  :options="
                    statusOptions.map((option) => ({
                      label: $t(option.label),
                      value: option.value,
                    }))
                  "
                  @change="handleFilterChange"
                />
                <Select
                  v-model:value="filters.vectorSyncStatus"
                  allow-clear
                  class="w-36"
                  :placeholder="$t('pages.ai.knowledge.filterVectorAll')"
                  :options="
                    vectorSyncOptions.map((option) => ({
                      label: $t(option.label),
                      value: option.value,
                    }))
                  "
                  @change="handleFilterChange"
                />
                <Select
                  v-model:value="filters.ocrMode"
                  allow-clear
                  class="w-32"
                  :placeholder="$t('pages.ai.knowledge.defaultOcrModeLabel')"
                  :options="
                    ocrModeOptions.map((option) => ({
                      label: $t(option.label),
                      value: option.value,
                    }))
                  "
                  @change="handleFilterChange"
                />
                <Select
                  v-model:value="filters.ocrFailureKind"
                  allow-clear
                  class="w-44"
                  :placeholder="
                    $t('pages.ai.knowledge.opsFilterOcrFailureKind')
                  "
                  :options="
                    ocrFailureKindOptions.map((option) => ({
                      label: $t(option.label),
                      value: option.value,
                    }))
                  "
                  @change="handleFilterChange"
                />
                <label class="flex items-center gap-2 text-sm">
                  <input v-model="filters.onlyFailed" type="checkbox" />
                  {{ $t('pages.ai.knowledge.filterOnlyFailed') }}
                </label>
                <label class="flex items-center gap-2 text-sm">
                  <input v-model="filters.onlyUnreadable" type="checkbox" />
                  {{ $t('pages.ai.knowledge.opsOnlyUnreadable') }}
                </label>
                <Button size="small" @click="resetFilters">
                  {{ $t('pages.ai.knowledge.clearFilter') }}
                </Button>
              </div>

              <div class="flex shrink-0 flex-wrap items-center gap-2">
                <span class="text-muted-foreground text-sm">
                  {{
                    $t('pages.ai.knowledge.opsSelectedCount', {
                      count: selectedRowKeys.length,
                    })
                  }}
                </span>
                <Select
                  v-model:value="batchOcrMode"
                  class="w-56"
                  :options="batchOcrModeOptions"
                />
                <Button
                  size="small"
                  type="primary"
                  :disabled="batchTargets.length === 0"
                  :loading="batchSubmitting"
                  @click="confirmBatchReprocess"
                >
                  {{ $t('pages.ai.knowledge.opsBatchSubmit') }}
                </Button>
                <Button
                  size="small"
                  danger
                  :disabled="batchRemoveTargets.length === 0"
                  :loading="batchSubmitting"
                  @click="confirmBatchRemove"
                >
                  {{ $t('pages.ai.knowledge.opsBatchRemove') }}
                </Button>
              </div>

              <Alert
                v-if="summary && summary.failed + summary.vectorFailed > 0"
                class="shrink-0"
                type="warning"
                show-icon
                :message="
                  $t('pages.ai.knowledge.failedDocsAlert', {
                    count: summary.failed + summary.vectorFailed,
                  })
                "
              />

              <Spin :spinning="loading" class="min-h-0 flex-1 overflow-auto">
                <Table
                  :columns="columns"
                  :data-source="rows"
                  :pagination="{
                    current: pager.pageNum,
                    pageSize: pager.pageSize,
                    total: pager.total,
                    showSizeChanger: true,
                  }"
                  :row-selection="{
                    selectedRowKeys,
                    onChange: handleSelectionChange,
                  }"
                  row-key="id"
                  size="small"
                  :scroll="{ x: 1200 }"
                  @change="handleTableChange"
                >
                  <template #bodyCell="{ column, record }">
                    <template v-if="column.key === 'knowledgeName'">
                      <span class="block truncate">{{
                        record.knowledgeName
                      }}</span>
                    </template>
                    <template v-else-if="column.key === 'fileName'">
                      <div class="flex flex-col">
                        <span class="truncate">{{ record.fileName }}</span>
                        <span class="text-muted-foreground font-mono text-xs">
                          {{ record.code }}
                        </span>
                      </div>
                    </template>
                    <template v-else-if="column.key === 'stage'">
                      <div class="flex flex-col gap-1">
                        <Tag :color="stageOf(record).color">
                          {{ $t(`pages.ai.knowledge.${stageOf(record).key}`) }}
                        </Tag>
                        <span
                          v-if="
                            record.status === 'Processing' ||
                            record.vectorSyncStatus === 'Syncing'
                          "
                          class="text-muted-foreground text-xs"
                        >
                          {{
                            $t('pages.ai.knowledge.stageProgressTip', {
                              percent: record.indexProgress,
                            })
                          }}
                        </span>
                      </div>
                    </template>
                    <template v-else-if="column.key === 'ocr'">
                      <div class="flex flex-col gap-1">
                        <span>
                          {{
                            $t(
                              `pages.ai.knowledge.${ocrModeLabelKey(record.ocrMode)}`,
                            )
                          }}
                        </span>
                        <Tooltip v-if="unreadablePages(record) > 0">
                          <template #title>{{
                            record.unreadablePages
                          }}</template>
                          <Tag color="orange">
                            {{
                              $t('pages.ai.knowledge.opsUnreadableShort', {
                                count: unreadablePages(record),
                              })
                            }}
                          </Tag>
                        </Tooltip>
                      </div>
                    </template>
                    <template v-else-if="column.key === 'failure'">
                      <div v-if="record.ocrFailureKind" class="mb-1">
                        <Tag color="red">
                          {{
                            $t(
                              `pages.ai.knowledge.${ocrFailureKindLabelKey(record.ocrFailureKind)}`,
                            )
                          }}
                        </Tag>
                      </div>
                      <Tooltip v-if="failureReason(record)">
                        <template #title>{{ failureReason(record) }}</template>
                        <span class="block truncate text-xs">
                          {{ failureReason(record) }}
                        </span>
                      </Tooltip>
                      <span
                        v-if="!failureReason(record) && !record.ocrFailureKind"
                        class="text-muted-foreground"
                      >
                        —
                      </span>
                    </template>
                    <template v-else-if="column.key === 'operations'">
                      <div class="flex flex-wrap items-center gap-1">
                        <Tooltip :title="permissionTip(record.canReprocess)">
                          <span>
                            <Dropdown
                              :menu="{
                                items: reprocessItems(record),
                                onClick: (info: { key: string }) =>
                                  handleReprocessMenu(record, info),
                              }"
                              :trigger="['click']"
                            >
                              <Button
                                size="small"
                                :disabled="!canReprocess(record)"
                              >
                                {{ $t('pages.ai.knowledge.reprocessAction') }}
                              </Button>
                            </Dropdown>
                          </span>
                        </Tooltip>
                        <Tooltip :title="permissionTip(record.canReprocess)">
                          <span>
                            <Button
                              size="small"
                              :disabled="!canCancel(record)"
                              @click="handleCancel(record)"
                            >
                              {{ $t('pages.ai.knowledge.cancelIndexAction') }}
                            </Button>
                          </span>
                        </Tooltip>
                        <Tooltip :title="permissionTip(record.canRemove)">
                          <span>
                            <Button
                              size="small"
                              danger
                              :disabled="!canRemove(record)"
                              @click="confirmRemove(record)"
                            >
                              {{ $t('pages.common.delete') }}
                            </Button>
                          </span>
                        </Tooltip>
                        <Button
                          size="small"
                          type="link"
                          @click="openWorkspace(record)"
                        >
                          {{ $t('pages.ai.knowledge.opsOpenWorkspace') }}
                        </Button>
                      </div>
                    </template>
                  </template>
                  <template #emptyText>
                    <Empty
                      :description="
                        knowledgeOptions.length === 0
                          ? $t('pages.ai.knowledge.opsNoKnowledge')
                          : $t('pages.ai.knowledge.opsNoData')
                      "
                    />
                  </template>
                </Table>
              </Spin>
            </div>
          </TabPane>

          <TabPane
            v-if="hasReprocessAccess"
            key="deadLetters"
            :tab="$t('pages.ai.knowledge.opsTabDeadLetters')"
          >
            <div class="flex h-full min-h-0 flex-col gap-3">
              <Alert
                class="shrink-0"
                type="info"
                show-icon
                :message="$t('pages.ai.knowledge.deadLetterHint')"
              />
              <div class="flex shrink-0 flex-wrap items-center gap-2">
                <Input
                  v-model:value="deadFilters.keyword"
                  allow-clear
                  class="w-56"
                  :placeholder="$t('pages.ai.knowledge.opsFilterKeyword')"
                  @press-enter="
                    () => {
                      deadPager.pageNum = 1;
                      loadDeadLetters();
                    }
                  "
                />
                <Select
                  v-model:value="deadFilters.knowledgeId"
                  allow-clear
                  class="w-48"
                  :placeholder="$t('pages.ai.knowledge.filterKnowledgeAll')"
                  :options="
                    knowledgeOptions.map((item) => ({
                      label: item.name,
                      value: Number(item.id),
                    }))
                  "
                  show-search
                  option-filter-prop="label"
                  @change="
                    () => {
                      deadPager.pageNum = 1;
                      loadDeadLetters();
                    }
                  "
                />
                <Button size="small" @click="resetDeadFilters">
                  {{ $t('pages.ai.knowledge.clearFilter') }}
                </Button>
              </div>

              <Spin
                :spinning="deadLoading"
                class="min-h-0 flex-1 overflow-auto"
              >
                <Table
                  :columns="deadColumns"
                  :data-source="deadRows"
                  :pagination="{
                    current: deadPager.pageNum,
                    pageSize: deadPager.pageSize,
                    total: deadPager.total,
                    showSizeChanger: true,
                  }"
                  row-key="id"
                  size="small"
                  :scroll="{ x: 1100 }"
                  @change="handleDeadTableChange"
                >
                  <template #bodyCell="{ column, record }">
                    <template v-if="column.key === 'knowledgeName'">
                      <span class="block truncate">{{
                        record.knowledgeName
                      }}</span>
                    </template>
                    <template v-else-if="column.key === 'fileName'">
                      <span class="block truncate">
                        {{ record.fileName || '—' }}
                      </span>
                    </template>
                    <template v-else-if="column.key === 'provider'">
                      <span class="block truncate">{{ record.provider }}</span>
                    </template>
                    <template v-else-if="column.key === 'failureCount'">
                      <span>{{ record.failureCount }}</span>
                    </template>
                    <template v-else-if="column.key === 'deadLetteredAt'">
                      <span>{{ record.deadLetteredAt ?? '—' }}</span>
                    </template>
                    <template v-else-if="column.key === 'lastError'">
                      <Tooltip v-if="record.lastError">
                        <template #title>{{ record.lastError }}</template>
                        <span class="block truncate text-xs">
                          {{ record.lastError }}
                        </span>
                      </Tooltip>
                      <span v-else class="text-muted-foreground">—</span>
                    </template>
                    <template v-else-if="column.key === 'operations'">
                      <Tooltip :title="permissionTip(record.canReset)">
                        <span>
                          <Button
                            size="small"
                            type="link"
                            :disabled="!hasReprocessAccess || !record.canReset"
                            @click="confirmResetDeadLetter(record)"
                          >
                            {{ $t('pages.ai.knowledge.resetDeadLetterAction') }}
                          </Button>
                        </span>
                      </Tooltip>
                    </template>
                  </template>
                  <template #emptyText>
                    <Empty
                      :description="$t('pages.ai.knowledge.opsNoDeadLetters')"
                    />
                  </template>
                </Table>
              </Spin>
            </div>
          </TabPane>
        </Tabs>
      </div>
    </div>

    <Modal
      v-model:open="batchResult.open"
      :title="batchResult.title"
      :footer="null"
      width="32rem"
    >
      <div class="flex flex-col gap-3">
        <div>
          {{
            $t('pages.ai.knowledge.opsBatchSucceeded', {
              count: batchResult.succeeded,
            })
          }}
        </div>
        <div v-if="batchResult.failures.length > 0">
          <div class="text-muted-foreground mb-2 text-sm">
            {{ $t('pages.ai.knowledge.opsBatchFailedList') }}
          </div>
          <div class="flex max-h-64 flex-col gap-1 overflow-auto">
            <div
              v-for="failure in batchResult.failures"
              :key="failure.documentId"
              class="bg-muted/40 flex items-center justify-between gap-2 rounded px-2 py-1 text-xs"
            >
              <span class="font-mono">{{ failure.documentId }}</span>
              <span class="min-w-0 flex-1 truncate text-red-600">
                {{ failure.reason }}
              </span>
            </div>
          </div>
        </div>
        <Button class="self-end" @click="batchResult.open = false">
          {{ $t('pages.ai.knowledge.opsBatchClose') }}
        </Button>
      </div>
    </Modal>
  </Page>
</template>
