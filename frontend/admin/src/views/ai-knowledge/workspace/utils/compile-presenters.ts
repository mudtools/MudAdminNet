import type {
  AiKnowledgeCompileEnqueueResult,
  AiKnowledgeCompileHealthVo,
  AiKnowledgeCompileStateVo,
} from '@/api/ai/knowledge/model';

/** 编译状态标签配色与文案键；未登记状态按待编译兜底 */
export const compileStatusMeta: Record<
  string,
  { color: string; label: string }
> = {
  pending: {
    color: 'default',
    label: 'pages.ai.knowledge.compileStatusPending',
  },
  compiling: {
    color: 'processing',
    label: 'pages.ai.knowledge.compileStatusCompiling',
  },
  ready: { color: 'success', label: 'pages.ai.knowledge.compileStatusReady' },
  failed: { color: 'error', label: 'pages.ai.knowledge.compileStatusFailed' },
  skipped: {
    color: 'warning',
    label: 'pages.ai.knowledge.compileStatusSkipped',
  },
};

export function resolveCompileStatusMeta(status: string) {
  return (
    compileStatusMeta[status] ?? {
      color: 'default',
      label: 'pages.ai.knowledge.compileStatusPending',
    }
  );
}

/** 编译阶段文案键；未登记阶段按原文展示 */
export const compileStageLabels: Record<string, string> = {
  claims: 'pages.ai.knowledge.compileStageClaims',
  graph: 'pages.ai.knowledge.compileStageGraph',
  ontology: 'pages.ai.knowledge.compileStageOntology',
  page_index: 'pages.ai.knowledge.compileStagePageIndex',
  tree: 'pages.ai.knowledge.compileStageTree',
  wiki: 'pages.ai.knowledge.compileStageWiki',
};

export function formatCompileStage(
  stage: null | string,
  t: (key: string) => string,
) {
  if (!stage) {
    return '';
  }
  const key = compileStageLabels[stage];
  return key ? t(key) : stage;
}

/** 是否有可下钻的编译产物（结构树 / 页码 / Wiki 任一非零） */
export function hasCompileArtifacts(row: AiKnowledgeCompileStateVo) {
  const counts = row.counts ?? {};
  return (
    (counts.structureNodes ?? 0) +
      (counts.pageIndexRows ?? 0) +
      (counts.wikiEntries ?? 0) >
    0
  );
}

/** 已编译时长：进行中按给定时刻计，终态按完成时刻计 */
export function formatCompileDuration(
  row: AiKnowledgeCompileStateVo,
  now: null | number,
) {
  if (!row.startedAtUtc) {
    return '';
  }
  const start = new Date(row.startedAtUtc).getTime();
  const end = row.finishedAtUtc
    ? new Date(row.finishedAtUtc).getTime()
    : (now ?? Date.now());
  const total = Math.max(0, Math.round((end - start) / 1000));
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const seconds = total % 60;
  const pad = (value: number) => String(value).padStart(2, '0');
  return hours > 0
    ? `${hours}:${pad(minutes)}:${pad(seconds)}`
    : `${pad(minutes)}:${pad(seconds)}`;
}

/** 顶部汇总 chip：就绪 / 排队 / 编译中 / 失败 / 跳过；点击按状态筛选 */
export interface CompileSummaryChip {
  className: string;
  count: number;
  key: string;
  label: string;
}

export function buildCompileSummary(
  current: AiKnowledgeCompileHealthVo | null,
  t: (key: string, params?: Record<string, unknown>) => string,
) {
  if (!current) {
    return [];
  }
  const chips: CompileSummaryChip[] = [
    {
      className: 'text-emerald-600',
      count: current.readyCount,
      key: 'ready',
      label: t('pages.ai.knowledge.compileSummaryReady', {
        count: current.readyCount,
      }),
    },
    {
      className: '',
      count: current.queuedCount,
      key: 'pending',
      label: t('pages.ai.knowledge.compileSummaryQueued', {
        count: current.queuedCount,
      }),
    },
    {
      className: 'text-blue-600',
      count: current.compilingCount,
      key: 'compiling',
      label: t('pages.ai.knowledge.compileSummaryCompiling', {
        count: current.compilingCount,
      }),
    },
    {
      className: 'text-red-500',
      count: current.failedCount,
      key: 'failed',
      label: t('pages.ai.knowledge.compileSummaryFailed', {
        count: current.failedCount,
      }),
    },
    {
      className: 'text-amber-600',
      count: current.skippedCount,
      key: 'skipped',
      label: t('pages.ai.knowledge.compileSummarySkipped', {
        count: current.skippedCount,
      }),
    },
  ];
  return chips.filter((chip) => chip.count > 0);
}

/**
 * 编译错误码中文说明。用 switch 分支返回 i18n key，
 * 避免新增 `Record<string, string>` 硬编码映射触发字典门禁。
 */
export function compileErrorCodeLabel(
  code: null | string,
  t: (key: string) => string,
) {
  switch (code) {
    case 'budget_exhausted':
      return t('pages.ai.knowledge.compileErrorBudgetExhausted');
    case 'compile_disabled':
      return t('pages.ai.knowledge.compileErrorCompileDisabled');
    case 'document_not_ready':
      return t('pages.ai.knowledge.compileErrorDocumentNotReady');
    case 'failed':
      return t('pages.ai.knowledge.compileErrorFailed');
    case 'graph_skipped':
      return t('pages.ai.knowledge.compileErrorGraphSkipped');
    case 'lease_expired':
      return t('pages.ai.knowledge.compileErrorLeaseExpired');
    case 'model_unavailable':
      return t('pages.ai.knowledge.compileErrorModelUnavailable');
    case 'parse_empty':
      return t('pages.ai.knowledge.compileErrorParseEmpty');
    case 'retry_exhausted':
      return t('pages.ai.knowledge.compileErrorRetryExhausted');
    default:
      return code ?? '';
  }
}

/** 排队/编译中且存在已落库产物时，提示上一代产物仍可用于检索 */
export function hasPreviousArtifactHint(row: AiKnowledgeCompileStateVo) {
  return (
    (row.status === 'pending' || row.status === 'compiling') &&
    !!row.artifactAvailable
  );
}

/** UTC 字符串格式化为本地时间（精确到秒）；无效值返回空串 */
export function formatUtcTime(value: null | string | undefined) {
  if (!value) {
    return '';
  }
  const time = new Date(value).getTime();
  if (Number.isNaN(time)) {
    return '';
  }
  const date = new Date(time);
  const pad = (input: number) => String(input).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
}

export interface CompileRowDetailItem {
  label: string;
  value: string;
}

/** 展开详情：目标/产物索引代次、尝试次数、租约到期时间（排障口径） */
export function buildCompileRowDetails(
  row: AiKnowledgeCompileStateVo,
  t: (key: string, params?: Record<string, unknown>) => string,
): CompileRowDetailItem[] {
  const items: CompileRowDetailItem[] = [
    {
      label: t('pages.ai.knowledge.compileDetailTargetGeneration'),
      value: String(row.targetIndexGeneration),
    },
    {
      label: t('pages.ai.knowledge.compileDetailArtifactGeneration'),
      value: String(row.artifactIndexGeneration),
    },
    {
      label: t('pages.ai.knowledge.compileDetailAttemptCount'),
      value: String(row.attemptCount),
    },
  ];
  const leaseUntil = formatUtcTime(row.leaseUntil);
  if (leaseUntil) {
    items.push({
      label: t('pages.ai.knowledge.compileDetailLeaseUntil'),
      value: leaseUntil,
    });
  }
  return items;
}

/** 重编结果文案：后端 message 优先，否则按 accepted/coalesced 数量走 i18n */
export function resolveRebuildMessage(
  result: AiKnowledgeCompileEnqueueResult,
  t: (key: string, params?: Record<string, unknown>) => string,
) {
  if (result.message) {
    return result.message;
  }
  if (result.status !== 'accepted') {
    return t('pages.ai.knowledge.compileRebuildSkipped');
  }
  return result.coalescedCount > 0
    ? t('pages.ai.knowledge.compileRebuildAcceptedCoalesced', {
        coalesced: result.coalescedCount,
        count: result.acceptedCount,
      })
    : t('pages.ai.knowledge.compileRebuildQueued');
}
