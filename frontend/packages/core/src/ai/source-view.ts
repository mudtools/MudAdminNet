import { TEXT_PREVIEW_EXTENSIONS } from '@mud/foundation/document';

/**
 * 原文视图纯函数（PRD-32 §7.2）：判定哪些格式可直接做文本级高亮，
 * 以及 PDF 页码归一化。扩展名清单唯一来源是 `@mud/foundation/document`，
 * 各端不再维护副本。
 */

/** 文件名是否可直接做文本级高亮（txt/md/csv 等，以 foundation 清单为准）。 */
export function isTextLikeFileName(fileName: string): boolean {
  const normalized = fileName.trim().toLowerCase();
  const index = normalized.lastIndexOf('.');
  if (index < 0 || index === normalized.length - 1) {
    return false;
  }
  return TEXT_PREVIEW_EXTENSIONS.has(normalized.slice(index + 1));
}

/**
 * PDF 页码归一化：后端 Page 为 1 基页码；缺失/非正数统一返回 null（调用方不跳页）。
 */
export function resolvePdfPageNumber(page?: null | number): null | number {
  if (page == null || !Number.isFinite(page)) {
    return null;
  }
  const value = Math.floor(page);
  return value >= 1 ? value : null;
}
