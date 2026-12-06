import type {
  AiKnowledgeDocument,
  AiKnowledgeVectorSyncStatus,
} from '@/api/ai/knowledge/model';

type TFn = (key: string, params?: Record<string, unknown>) => string;

/** 文档索引状态 → 文案（未知状态按「待索引」兜底） */
export function statusText(t: TFn, status: string): string {
  switch (status) {
    case 'Failed': {
      return t('pages.system.aiKnowledge.statusFailed');
    }
    case 'Processing': {
      return t('pages.system.aiKnowledge.statusProcessing');
    }
    case 'Ready': {
      return t('pages.system.aiKnowledge.statusReady');
    }
    default: {
      return t('pages.system.aiKnowledge.statusPending');
    }
  }
}

/** 文档索引状态 → 标签颜色 */
export function statusColor(status: string): string {
  switch (status) {
    case 'Failed': {
      return 'red';
    }
    case 'Processing': {
      return 'blue';
    }
    case 'Ready': {
      return 'green';
    }
    default: {
      return 'gold';
    }
  }
}

/** 向量同步状态 → 文案 */
export function vectorSyncText(
  t: TFn,
  status: AiKnowledgeVectorSyncStatus | string,
): string {
  switch (status) {
    case 'Failed': {
      return t('pages.system.aiKnowledge.vectorFailed');
    }
    case 'Synced': {
      return t('pages.system.aiKnowledge.vectorSynced');
    }
    case 'Syncing': {
      return t('pages.system.aiKnowledge.vectorSyncing');
    }
    default: {
      return t('pages.system.aiKnowledge.vectorPending');
    }
  }
}

/**
 * 向量同步状态 → 标签颜色。
 * 关键：`Synced` 必须命中绿色分支（此前复用 statusColor 导致已同步显示为警告黄）。
 */
export function vectorSyncColor(
  status: AiKnowledgeVectorSyncStatus | string,
): string {
  switch (status) {
    case 'Failed': {
      return 'red';
    }
    case 'Synced': {
      return 'green';
    }
    case 'Syncing': {
      return 'blue';
    }
    default: {
      return 'gold';
    }
  }
}

/** 文件大小人类可读格式 */
export function formatSize(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`;
  }
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

/**
 * 失败文档数：与后端 `AiKnowledgeVo.FailedDocumentCount` 同口径
 * （status === Failed 或 vectorSyncStatus === Failed）。
 */
export function countFailed(docs: AiKnowledgeDocument[]): number {
  return docs.filter(
    (doc) => doc.status === 'Failed' || doc.vectorSyncStatus === 'Failed',
  ).length;
}

/**
 * 同步中文档数：与后端 `AiKnowledgeVo.SyncingDocumentCount` 同口径
 * （status ∈ {Pending, Processing} 或 vectorSyncStatus ∈ {Pending, Syncing}）。
 */
export function countSyncing(docs: AiKnowledgeDocument[]): number {
  return docs.filter(
    (doc) =>
      doc.status === 'Pending' ||
      doc.status === 'Processing' ||
      doc.vectorSyncStatus === 'Pending' ||
      doc.vectorSyncStatus === 'Syncing',
  ).length;
}

/** 就绪文档数：与后端 `AiKnowledgeVo.ReadyDocumentCount` 同口径（status === Ready） */
export function countReady(docs: AiKnowledgeDocument[]): number {
  return docs.filter((doc) => doc.status === 'Ready').length;
}
