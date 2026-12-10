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

import { computed, h, onMounted, onUnmounted, reactive, ref, watch } from 'vue';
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
import {
  DashboardOutlined,
  DeleteOutlined,
  ReloadOutlined,
  SyncOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  message,
  Modal,
  Select,
  TabPane,
  Tabs,
  Tag,
  Tooltip,
} from 'antdv-next';

import { isReprocessableStatus } from '../utils/helpers';
import DeadLetterSearch from './components/dead-letter-search.vue';
import DeadLetterTable from './components/dead-letter-table.vue';
import DocumentQueueTable from './components/document-queue-table.vue';
import QueueSearch from './components/queue-search.vue';
import { ocrModeOptions, resolveStatusGroups } from './data';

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
/** 文档队列查询条件：由标准搜索表单收集并提交，提交后写回该对象再拉取列表。 */
const docQuery = reactive({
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

/** 运行期诊断分组：把状态快照擦平为三组字段，供头部面板渲染。 */
const statusGroups = computed(() =>
  status.value ? resolveStatusGroups(status.value, t) : [],
);

/** 顶部状态条 chip：由 10 项快照聚合而来，异常项可点击直达处置入口。 */
type SummaryChipColor = 'blue' | 'default' | 'green' | 'red';

interface SummaryChip {
  key: string;
  labelKey: string;
  icon: string;
  value: number;
  color: SummaryChipColor;
  action: 'filterFailed' | 'openDeadLetters' | null;
  tip?: string;
}

function chipColor(
  active: boolean,
  tone: Exclude<SummaryChipColor, 'default'>,
): SummaryChipColor {
  return active ? tone : 'default';
}

const summaryChips = computed<SummaryChip[]>(() => {
  const snapshot = summary.value;
  if (!snapshot) {
    return [];
  }
  const failed = snapshot.failed + snapshot.vectorFailed;
  const deadLettered = snapshot.deadLettered;
  return [
    {
      key: 'inProgress',
      labelKey: 'opsCountInProgress',
      icon: 'icon-[lucide--clock]',
      value: snapshot.pending + snapshot.processing,
      color: chipColor(snapshot.pending + snapshot.processing > 0, 'blue'),
      action: null,
      tip: t('pages.ai.knowledge.opsProgressTip', {
        pending: snapshot.pending,
        processing: snapshot.processing,
      }),
    },
    {
      key: 'syncing',
      labelKey: 'opsCountSyncing',
      icon: 'icon-[lucide--send]',
      value: snapshot.vectorPending + snapshot.vectorSyncing,
      color: chipColor(
        snapshot.vectorPending + snapshot.vectorSyncing > 0,
        'blue',
      ),
      action: null,
      tip: t('pages.ai.knowledge.opsSyncingTip', {
        vectorPending: snapshot.vectorPending,
        vectorSyncing: snapshot.vectorSyncing,
      }),
    },
    {
      key: 'ready',
      labelKey: 'opsCountReady',
      icon: 'icon-[lucide--circle-check]',
      value: snapshot.ready,
      color: chipColor(snapshot.ready > 0, 'green'),
      action: null,
    },
    {
      key: 'failed',
      labelKey: 'opsCountFailed',
      icon: 'icon-[lucide--circle-x]',
      value: failed,
      color: chipColor(failed > 0, 'red'),
      action: failed > 0 ? 'filterFailed' : null,
      tip: t('pages.ai.knowledge.opsFailedTip', {
        failed: snapshot.failed,
        vectorFailed: snapshot.vectorFailed,
      }),
    },
    {
      key: 'deadLettered',
      labelKey: 'opsDeadLettered',
      icon: 'icon-[lucide--inbox]',
      value: deadLettered,
      color: chipColor(deadLettered > 0, 'red'),
      action: deadLettered > 0 && hasReprocessAccess ? 'openDeadLetters' : null,
    },
  ];
});

function handleSummaryChip(chip: SummaryChip) {
  if (chip.action === 'filterFailed') {
    activeTab.value = 'documents';
    // 勾选开关变化已由 watch 触发查询；重复点击时兜底手动刷新一次。
    if (docQuery.onlyFailed) {
      pager.pageNum = 1;
      void loadDocuments();
    }
    docQuery.onlyFailed = true;
  } else if (chip.action === 'openDeadLetters') {
    // Tab 的 change 只由用户点击触发，程序化切换需自行拉取一次。
    activeTab.value = 'deadLetters';
    void loadDeadLetters();
  }
}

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
/** 死信查询条件：同样由标准搜索表单提交驱动。 */
const deadQuery = reactive({
  keyword: '',
  knowledgeId: undefined as number | undefined,
});
const deadPager = reactive({
  pageNum: 1,
  pageSize: DefaultPageSize,
  total: 0,
});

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
      keyword: docQuery.keyword?.trim() || undefined,
      knowledgeId: docQuery.knowledgeId,
      ocrMode: docQuery.ocrMode,
      ocrFailureKind: docQuery.ocrFailureKind,
      onlyFailed: docQuery.onlyFailed,
      onlyUnreadable: docQuery.onlyUnreadable,
      pageNum: pager.pageNum,
      pageSize: pager.pageSize,
      status: docQuery.status,
      vectorSyncStatus: docQuery.vectorSyncStatus,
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

/** 提交标准搜索表单：写回查询条件并回到第一页重新拉取。 */
function handleDocumentSearch(values: Record<string, unknown>) {
  Object.assign(docQuery, values);
  // 标准搜索表单清空关键词时会提交 undefined，归一化为空串，保持 keyword 恒为字符串
  docQuery.keyword = typeof values.keyword === 'string' ? values.keyword : '';
  pager.pageNum = 1;
  void loadDocuments();
}

/** 清空标准搜索表单：查询条件复位后重新拉取。 */
function handleDocumentReset() {
  Object.assign(docQuery, {
    keyword: '',
    knowledgeId: undefined,
    status: undefined,
    vectorSyncStatus: undefined,
    ocrMode: undefined,
    ocrFailureKind: undefined,
    onlyFailed: false,
    onlyUnreadable: false,
  });
  pager.pageNum = 1;
  void loadDocuments();
}

/** 工具栏开关（仅看失败 / 仅看有不可读页）勾选后即时生效。 */
watch([() => docQuery.onlyFailed, () => docQuery.onlyUnreadable], () => {
  pager.pageNum = 1;
  void loadDocuments();
});

/** 与单库列表一致：处理中/待处理交给后台，不重复提交 */
function canReprocess(row: AiKnowledgeOpsDocument): boolean {
  return (
    hasReprocessAccess && row.canReprocess && isReprocessableStatus(row.status)
  );
}

function canCancel(row: AiKnowledgeOpsDocument): boolean {
  return hasReprocessAccess && row.canReprocess && row.status === 'Processing';
}

function canRemove(row: AiKnowledgeOpsDocument): boolean {
  return hasRemoveAccess && row.canRemove;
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
      keyword: deadQuery.keyword?.trim() || undefined,
      knowledgeId: deadQuery.knowledgeId,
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

/** 死信搜索提交与清空，语义同文档队列。 */
function handleDeadLetterSearch(values: Record<string, unknown>) {
  Object.assign(deadQuery, values);
  // 同文档队列：关键词清空会提交 undefined，这里归一化为空串
  deadQuery.keyword = typeof values.keyword === 'string' ? values.keyword : '';
  deadPager.pageNum = 1;
  void loadDeadLetters();
}

function handleDeadLetterReset() {
  Object.assign(deadQuery, {
    keyword: '',
    knowledgeId: undefined,
  });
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
            <Button
              :icon="h(DashboardOutlined)"
              size="small"
              @click="statusOpen = !statusOpen"
            >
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

      <!-- 状态条：10 项快照聚合为总数 + 5 个 Tag；异常项高亮且可点击直达处置 -->
      <div
        class="summary-status flex shrink-0 flex-wrap items-center gap-2 px-1 text-sm"
      >
        <span class="text-muted-foreground inline-flex items-center gap-1.5">
          <span class="icon-[lucide--files] size-4"></span>
          {{
            $t('pages.ai.knowledge.opsSummaryTotal', {
              count: summary?.total ?? 0,
            })
          }}
        </span>
        <Tooltip v-for="chip in summaryChips" :key="chip.key" :title="chip.tip">
          <Tag
            :color="chip.color"
            :class="chip.action ? 'cursor-pointer' : ''"
            @click="handleSummaryChip(chip)"
          >
            <span class="size-3.5" :class="chip.icon"></span>
            {{ $t(`pages.ai.knowledge.${chip.labelKey}`) }}
            <span class="font-semibold tabular-nums">{{ chip.value }}</span>
          </Tag>
        </Tooltip>
      </div>

      <!-- 文档队列 / 向量删除死信 -->
      <div class="card-box flex min-h-0 flex-1 flex-col overflow-hidden p-3">
        <Tabs
          v-model:active-key="activeTab"
          class="min-h-0 flex-1"
          @change="handleTabChange"
        >
          <TabPane
            key="documents"
            :tab="$t('pages.ai.knowledge.opsTabDocuments')"
          >
            <div class="flex h-full min-h-0 flex-col gap-3">
              <QueueSearch
                v-model:only-failed="docQuery.onlyFailed"
                v-model:only-unreadable="docQuery.onlyUnreadable"
                :knowledge-options="knowledgeOptions"
                @reset="handleDocumentReset"
                @submit="handleDocumentSearch"
              />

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
                  :icon="h(SyncOutlined)"
                  @click="confirmBatchReprocess"
                >
                  {{ $t('pages.ai.knowledge.opsBatchSubmit') }}
                </Button>
                <Button
                  size="small"
                  danger
                  :disabled="batchRemoveTargets.length === 0"
                  :loading="batchSubmitting"
                  :icon="h(DeleteOutlined)"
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

              <DocumentQueueTable
                class="min-h-0 flex-1"
                :loading="loading"
                :rows="rows"
                :pager="pager"
                :selected-row-keys="selectedRowKeys"
                :has-reprocess-access="hasReprocessAccess"
                :has-remove-access="hasRemoveAccess"
                :no-knowledge="knowledgeOptions.length === 0"
                @cancel="handleCancel"
                @remove="confirmRemove"
                @open-workspace="openWorkspace"
                @reprocess="(row, mode) => confirmReprocess(row, mode)"
                @selection-change="handleSelectionChange"
                @change="handleTableChange"
              />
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
              <DeadLetterSearch
                :knowledge-options="knowledgeOptions"
                @reset="handleDeadLetterReset"
                @submit="handleDeadLetterSearch"
              />

              <DeadLetterTable
                class="min-h-0 flex-1"
                :loading="deadLoading"
                :rows="deadRows"
                :pager="deadPager"
                :has-reprocess-access="hasReprocessAccess"
                @reset="confirmResetDeadLetter"
                @change="handleDeadTableChange"
              />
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
<style lang="scss" scoped>
/**
 * antdv-next 的 Tabs 结构与 antd 5 不同：
 * `.ant-tabs-body-holder` → `.ant-tabs-body` → `.ant-tabs-content`（每个面板）三层默认都不承载高度，
 * 导致内部表格的高度链断裂——表体无法撑满、空态偏上、分页不贴底。
 * 这里补齐高度链（选择器带子代关系，可同时覆盖嵌套 Tabs），与工作台页保持一致。
 */
:deep(.ant-tabs > .ant-tabs-body-holder) {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

:deep(.ant-tabs > .ant-tabs-body-holder > .ant-tabs-body) {
  display: flex;
  flex: 1 1 auto;
  flex-direction: column;
  min-height: 0;
}

:deep(.ant-tabs > .ant-tabs-body-holder > .ant-tabs-body > .ant-tabs-content) {
  flex: 1 1 auto;
  min-height: 0;
  overflow: hidden;
}
</style>
