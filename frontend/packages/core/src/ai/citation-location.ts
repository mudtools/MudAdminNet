/**
 * 引用位置信息（PRD-32 §7.2）：把 citation 的页码 / 绝对字符区间 / heading
 * 拆成结构化片段，三端按各自语言渲染；另提供中文直出与相关度格式化便捷方法。
 */

/** 引用位置的结构化片段；缺字段不出现在返回值中。 */
export interface CitationLocationParts {
  /** 1 基页码 */
  page?: number;
  /** 全文绝对字符区间 [start, end) */
  range?: { end: number; start: number };
  /** 所属标题路径 */
  heading?: string;
}

/** 从 citation 提取位置片段；无可用信息时返回空对象。 */
export function buildCitationLocationParts(citation: {
  endPosition?: null | number;
  heading?: null | string;
  page?: null | number;
  startPosition?: null | number;
}): CitationLocationParts {
  const parts: CitationLocationParts = {};
  const page = citation.page;
  if (typeof page === 'number' && Number.isFinite(page) && page >= 1) {
    parts.page = Math.floor(page);
  }
  const { endPosition, startPosition } = citation;
  if (
    typeof startPosition === 'number' &&
    typeof endPosition === 'number' &&
    Number.isFinite(startPosition) &&
    Number.isFinite(endPosition) &&
    endPosition > startPosition
  ) {
    parts.range = {
      end: Math.floor(endPosition),
      start: Math.floor(startPosition),
    };
  }
  if (citation.heading) {
    parts.heading = citation.heading;
  }
  return parts;
}

/** 中文直出位置文案，例如「第 5 页 · 区间 120–340 · 章节标题」；无信息返回空串。 */
export function formatCitationLocation(
  citation: Parameters<typeof buildCitationLocationParts>[0],
): string {
  const parts: string[] = [];
  const location = buildCitationLocationParts(citation);
  if (location.page != null) {
    parts.push(`第 ${location.page} 页`);
  }
  if (location.range) {
    parts.push(`区间 ${location.range.start}\u2013${location.range.end}`);
  }
  if (location.heading) {
    parts.push(location.heading);
  }
  return parts.join(' · ');
}

/** 检索分数展示：有限数值保留 4 位小数，其余返回 '-'。 */
export function formatCitationScore(score: null | number | undefined): string {
  return typeof score === 'number' && Number.isFinite(score)
    ? score.toFixed(4)
    : '-';
}
