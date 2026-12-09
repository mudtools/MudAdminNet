/**
 * 原文视图纯函数（PRD-20 F5.2 / D10 一期）：把 chunk 的绝对字符区间安全地映射为
 * 高亮分段，并判定哪些格式可直接做文本级高亮。纯函数、无副作用，配套单测
 * 见 __tests__/source-view.test.ts。
 */

/** 高亮分段：连续的非命中片段与命中片段交替，渲染层按 highlight 决定样式。 */
export interface HighlightSegment {
  highlight: boolean;
  text: string;
}

/** 可直接按文本高亮的扩展名（统一小写、不含点）。 */
export const textLikeExtensions = new Set([
  'csv',
  'json',
  'log',
  'markdown',
  'md',
  'tsv',
  'txt',
  'xml',
  'yaml',
  'yml',
]);

/**
 * 把 [start, end) 收敛到 [0, length]：负值抬到 0，越界压到 length，
 * 保证渲染层永远不会切出 undefined。
 */
export function clampRange(
  start: number,
  end: number,
  length: number,
): { end: number; start: number } {
  const safeLength = Math.max(0, length);
  const clampedStart = Math.min(Math.max(0, Math.floor(start)), safeLength);
  const clampedEnd = Math.min(Math.max(0, Math.floor(end)), safeLength);
  return { end: Math.max(clampedStart, clampedEnd), start: clampedStart };
}

/**
 * 按绝对字符区间把全文切成「非命中 / 命中」交替的分段。
 * 区间为空或越界时被裁剪；完全未命中时返回单个非命中分段。
 */
export function buildHighlightSegments(
  text: string,
  start: null | number | undefined,
  end: null | number | undefined,
): HighlightSegment[] {
  if (text.length === 0) {
    return [];
  }
  if (start == null || end == null || end <= start) {
    return [{ highlight: false, text }];
  }
  const range = clampRange(start, end, text.length);
  const segments: HighlightSegment[] = [];
  if (range.start > 0) {
    segments.push({ highlight: false, text: text.slice(0, range.start) });
  }
  if (range.end > range.start) {
    segments.push({
      highlight: true,
      text: text.slice(range.start, range.end),
    });
  }
  if (range.end < text.length) {
    segments.push({ highlight: false, text: text.slice(range.end) });
  }
  return segments;
}

/** 文件名是否可直接做文本级高亮（txt/md/csv 等）。 */
export function isTextLikeFile(fileName: string): boolean {
  const normalized = fileName.trim().toLowerCase();
  const index = normalized.lastIndexOf('.');
  if (index < 0 || index === normalized.length - 1) {
    return false;
  }
  return textLikeExtensions.has(normalized.slice(index + 1));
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
