/** 回显接口单页上限 */
export const ResolvePageSize = 500;

interface PageResult<T> {
  rows?: null | T[];
  total?: null | number;
}

/**
 * 回显分页拉全：首屏沿用调用方给定页大小，总数字段超过首页条数时继续翻页，
 * 避免键数量超过单页上限时静默丢失回显项。
 */
export async function fetchAllRows<T>(
  fetchPage: (pageNum: number, pageSize: number) => Promise<PageResult<T>>,
  initialPageSize: number,
): Promise<T[]> {
  const first = await fetchPage(1, initialPageSize);
  const rows = [...(first.rows ?? [])];
  const total = first.total ?? rows.length;
  if (total <= rows.length) {
    return rows;
  }
  // 首页页大小可能小于单页上限：按满页大小从第 1 页重取，避免页大小错位导致漏行
  const full: T[] = [];
  const pages = Math.ceil(total / ResolvePageSize);
  for (let page = 1; page <= pages; page++) {
    const next = await fetchPage(page, ResolvePageSize);
    const pageRows = next.rows ?? [];
    full.push(...pageRows);
    if (pageRows.length === 0) {
      break;
    }
  }
  return full;
}

/** 首屏页大小：至少 20，且不超过单页上限 */
export function initialResolvePageSize(keyCount: number) {
  return Math.min(ResolvePageSize, Math.max(keyCount, 20));
}
