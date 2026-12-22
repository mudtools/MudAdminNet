/**
 * 引用编号解析（PRD-32 §7.2）：后端正文输出 `[k]`（1 基、首次出现顺序），
 * 前端只负责 `k - 1` 到 citations 数组下标的映射，不做任何文本重写。
 */

/** k 是否为合法引用编号（1 基且不超过 citations 条数）。 */
export function isCitationIndex(k: number, count: number): boolean {
  return Number.isInteger(k) && k >= 1 && k <= count;
}

/** 按 1 基编号取引用；越界或空列表返回 null。 */
export function resolveCitation<T extends { chunkId: unknown }>(
  citations: null | readonly T[] | undefined,
  k: number,
): null | T {
  if (!citations || !isCitationIndex(k, citations.length)) {
    return null;
  }
  return citations[k - 1] ?? null;
}
