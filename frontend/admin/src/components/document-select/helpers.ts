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
