import type {
  AiKnowledgeDocumentStatus,
  AiKnowledgeVectorSyncStatus,
} from '@/api/ai/knowledge/model';

/** 文档处理阶段的展示描述（合并 status + vectorSyncStatus 两列） */
export interface DocumentStage {
  /** i18n key 后缀，完整键为 `pages.ai.knowledge.${key}` */
  key:
    | 'stageCancelled'
    | 'stageCancelling'
    | 'stageChunking'
    | 'stageFailed'
    | 'stagePending'
    | 'stageReady'
    | 'stageVectorizing'
    | 'stageVectorPending';
  /** antd Tag 颜色 */
  color: string;
}

/**
 * 文档处理阶段派生。
 *
 * 优先级：`Cancelled` 终态 > `Failed`（任一维度）> `Ready + Synced` > `Ready + 向量中` > `Processing`（取消中）> `Processing` > `Pending`。
 * `Cancelling` 是派生状态（`Processing + cancelRequested`），不落库。
 * 仅用于展示，**不参与计数**（计数口径见后端 `AiKnowledgeDocumentCounts`）。
 */
export function documentStageOf(
  status: AiKnowledgeDocumentStatus | string,
  vectorSyncStatus: AiKnowledgeVectorSyncStatus | string,
  cancelRequested = false,
): DocumentStage {
  if (status === 'Cancelled') {
    return { color: 'default', key: 'stageCancelled' };
  }
  if (status === 'Failed' || vectorSyncStatus === 'Failed') {
    return { color: 'red', key: 'stageFailed' };
  }
  if (status === 'Ready') {
    if (vectorSyncStatus === 'Synced') {
      return { color: 'green', key: 'stageReady' };
    }
    return {
      color: 'blue',
      key:
        vectorSyncStatus === 'Syncing'
          ? 'stageVectorizing'
          : 'stageVectorPending',
    };
  }
  if (status === 'Processing') {
    return cancelRequested
      ? { color: 'orange', key: 'stageCancelling' }
      : { color: 'blue', key: 'stageChunking' };
  }
  return { color: 'default', key: 'stagePending' };
}

/**
 * 单行是否可重新索引：`Pending` / `Processing` 交给后台任务，重复提交会被领域规则拒绝。
 *
 * `pickReprocessableDocuments` 与跨库队列的行级判断共用该谓词，避免两处状态白名单漂移。
 */
export function isReprocessableStatus(status: string): boolean {
  return status === 'Ready' || status === 'Failed' || status === 'Cancelled';
}

/**
 * 批量重新索引的候选集合：只保留「可召回 / 解析失败 / 已取消」的行。
 *
 * `Pending` / `Processing` 交给后台任务，重复提交会被领域规则拒绝（"文档正在索引中"），
 * 与其把失败抛给用户，不如在前端就过滤掉并提示忽略条数。
 */
export function pickReprocessableDocuments<T extends { status: string }>(
  rows: T[],
): T[] {
  return rows.filter((row) => isReprocessableStatus(row.status));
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
 * 原文下载按钮显隐：文档就绪 + 服务端下发的源文档下载能力位。
 *
 * 导入文档的原文来自文档中心，能力位由源文档 ACL 与 `document:document:download` 共同决定；
 * 缺省按不可下载处理，避免在能力未知时暴露入口（服务端仍会独立复核）。
 */
export function canDownloadOriginal(document: {
  canDownloadOriginal?: boolean;
  status: string;
}): boolean {
  return document.status === 'Ready' && document.canDownloadOriginal === true;
}

/** 校对同步态是否仍在推进：驱动文档列表轻量轮询与失败定位 */
export function hasPendingProofreadSync(
  rows: Array<{ hasActiveProofread?: boolean; proofreadSyncStatus?: string }>,
): boolean {
  return rows.some(
    (row) =>
      row.hasActiveProofread === true ||
      row.proofreadSyncStatus === 'pending' ||
      row.proofreadSyncStatus === 'processing' ||
      row.proofreadSyncStatus === 'syncing',
  );
}

/**
 * 来源展示（B-5）：`sourceDocumentId` 有值为文档中心导入，否则为知识库直传。
 *
 * 直传文档不返回 `documentId`，调用方据此决定是否展示来源编号提示。
 */
export function documentSourceOf(row: { sourceDocumentId?: null | string }): {
  documentId?: string;
  key: 'sourceDirect' | 'sourceDocumentCenter';
} {
  const documentId = row.sourceDocumentId
    ? String(row.sourceDocumentId)
    : undefined;
  return documentId
    ? { documentId, key: 'sourceDocumentCenter' }
    : { key: 'sourceDirect' };
}
