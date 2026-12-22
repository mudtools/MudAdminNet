import type { AiHighlightRange } from '@mud/contracts/ai';

/** 渲染分段：连续的非命中片段与命中片段交替，渲染层只按 highlight 决定样式。 */
export interface HighlightSegment {
  highlight: boolean;
  text: string;
}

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
 * 把后端已合并去重的命中区间映射为渲染分段（PRD-25 §4.6.1）。
 *
 * 单一实现约束：区间只在后端计算，前端**不再做分词/命中切分**；这里只负责
 * 越界收敛与排序，避免后端换口径时前端产生第二套实现。
 * 用途：引用卡片 / 详情 / 悬浮卡的片段高亮。
 */
export function buildHighlightSegments(
  text: string,
  ranges: null | readonly AiHighlightRange[] | undefined,
): HighlightSegment[] {
  if (text.length === 0) {
    return [];
  }
  const sorted = [...(ranges ?? [])]
    .filter((range) => range.end > range.start)
    .sort((left, right) => left.start - right.start);
  if (sorted.length === 0) {
    return [{ highlight: false, text }];
  }

  const segments: HighlightSegment[] = [];
  let cursor = 0;
  for (const range of sorted) {
    const start = Math.min(Math.max(0, Math.floor(range.start)), text.length);
    const end = Math.min(Math.max(0, Math.floor(range.end)), text.length);
    if (end <= start) {
      continue;
    }
    if (start > cursor) {
      segments.push({ highlight: false, text: text.slice(cursor, start) });
    }
    // 区间可能互相重叠或首尾相接（旧数据）：跳过已覆盖部分，并把相邻命中合并为一段，
    // 避免渲染成两个视觉上连续但 DOM 重复的 <mark>。
    const from = Math.max(start, cursor);
    if (end > from) {
      const previous =
        segments.length > 0 ? segments[segments.length - 1] : null;
      if (previous?.highlight && from === cursor) {
        previous.text += text.slice(from, end);
      } else {
        segments.push({ highlight: true, text: text.slice(from, end) });
      }
      cursor = end;
    }
  }
  if (cursor < text.length) {
    segments.push({ highlight: false, text: text.slice(cursor) });
  }
  return segments;
}

/**
 * 按全文绝对字符区间把文本切成「非命中 / 命中」交替的分段。
 * 区间为空或越界时被裁剪；完全未命中时返回单个非命中分段。
 * 用途：原文查看器对文本类文件做区间定位高亮。
 */
export function buildTextRangeSegments(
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
