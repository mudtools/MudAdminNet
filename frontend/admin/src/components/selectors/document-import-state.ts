import type { ID } from '@/api/common';

/** 判定可选性所需的最小字段集（文档列表行与选择器行都满足） */
export interface ImportCandidate {
  allowedActions?: readonly string[];
  knowledgeImports?: ReadonlyArray<{ knowledgeId: ID }>;
}

/** 候选文档相对目标知识库的可选状态 */
export type DocumentImportState = 'imported' | 'noEdit' | 'selectable';

/**
 * 判断文档相对目标知识库的可选性。
 *
 * 判重口径与后端 `ImportDocumentsToKnowledgeCommandHandler` 一致：只比较目标库，
 * 同一文档导入到其他库不影响本库的可选性；「已导入」优先于「无编辑权限」，
 * 避免同一行同时被打上两个互相矛盾的标签。
 */
export function documentImportState(
  row: ImportCandidate,
  knowledgeId: string,
): DocumentImportState {
  if (
    row.knowledgeImports?.some(
      (item) => String(item.knowledgeId) === String(knowledgeId),
    )
  ) {
    return 'imported';
  }
  if (!row.allowedActions?.includes('edit')) {
    return 'noEdit';
  }
  return 'selectable';
}

/** 候选文档的三分类结果（弹窗按状态列渲染，批量导入按此校验） */
export interface DocumentPickGroups<T> {
  /** 不可选：已在目标库（整篇判重按（文档, 库）对） */
  imported: T[];
  /** 不可选：无编辑权限 */
  noEdit: T[];
  /** 可选：有编辑权限且尚未导入到目标库 */
  selectable: T[];
}

/** 批量场景下的三分类；与单个文档的判定共用同一套口径 */
export function pickImportableDocuments<T extends ImportCandidate>(
  rows: T[],
  knowledgeId: string,
): DocumentPickGroups<T> {
  const groups: DocumentPickGroups<T> = {
    imported: [],
    noEdit: [],
    selectable: [],
  };
  for (const row of rows) {
    groups[documentImportState(row, knowledgeId)].push(row);
  }
  return groups;
}
