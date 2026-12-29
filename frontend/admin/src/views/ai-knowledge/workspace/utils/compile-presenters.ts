import type { AiKnowledgeCompileStateVo } from '@/api/ai/knowledge/model';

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
