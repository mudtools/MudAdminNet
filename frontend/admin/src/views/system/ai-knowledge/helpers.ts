import type {
  AiKnowledgeDocumentStatus,
  AiKnowledgeVectorSyncStatus,
} from '@/api/ai/knowledge/model';

/** 文档处理阶段的展示描述（合并 status + vectorSyncStatus 两列） */
export interface DocumentStage {
  /** i18n key 后缀，完整键为 `pages.system.aiKnowledge.${key}` */
  key:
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
 * 文档处理阶段派生（PRD-10 附录 A）。
 *
 * 优先级：`Failed`（任一维度）> `Ready + Synced` > `Ready + 向量中` > `Processing` > `Pending`。
 * 仅用于展示，**不参与计数**（计数口径见后端 `AiKnowledgeDocumentCounts`）。
 */
export function documentStageOf(
  status: AiKnowledgeDocumentStatus | string,
  vectorSyncStatus: AiKnowledgeVectorSyncStatus | string,
): DocumentStage {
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
    return { color: 'blue', key: 'stageChunking' };
  }
  return { color: 'default', key: 'stagePending' };
}

/**
 * 批量重新索引的候选集合：只保留「可召回 / 解析失败」的行。
 *
 * `Pending` / `Processing` 交给后台任务，重复提交会被领域规则拒绝（"文档正在索引中"），
 * 与其把失败抛给用户，不如在前端就过滤掉并提示忽略条数。
 */
export function pickReprocessableDocuments<T extends { status: string }>(
  rows: T[],
): T[] {
  return rows.filter(
    (row) => row.status === 'Ready' || row.status === 'Failed',
  );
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
