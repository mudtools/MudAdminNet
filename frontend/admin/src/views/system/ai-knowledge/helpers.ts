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

/** 从文档中心挑选候选文档的三分类（已导入优先于无编辑权限，避免两个标签互相矛盾） */
export interface DocumentPickGroups<T> {
  /** 不可选：已在目标库（整篇判重按（文档, 库）对） */
  imported: T[];
  /** 不可选：无编辑权限 */
  noEdit: T[];
  /** 可选：有编辑权限且尚未导入到目标库 */
  selectable: T[];
}

/**
 * 按目标库把文档中心候选行分成「可选 / 已在库 / 无编辑权限」。
 *
 * 判重口径与后端 `ImportDocumentsToKnowledgeCommandHandler` 一致：只比较目标库，
 * 同一文档导入到其他库不影响本库的可选性。
 */
export function pickImportableDocuments<
  T extends {
    allowedActions?: string[];
    knowledgeImports?: Array<{ knowledgeId: string }>;
  },
>(rows: T[], knowledgeId: string): DocumentPickGroups<T> {
  const selectable: T[] = [];
  const imported: T[] = [];
  const noEdit: T[] = [];
  for (const row of rows) {
    if (
      row.knowledgeImports?.some(
        (item) => String(item.knowledgeId) === String(knowledgeId),
      )
    ) {
      imported.push(row);
      continue;
    }
    if (!row.allowedActions?.includes('edit')) {
      noEdit.push(row);
      continue;
    }
    selectable.push(row);
  }
  return { imported, noEdit, selectable };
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
