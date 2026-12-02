import type {
  ComputedDocumentShareStatus,
  DocumentCategory,
  DocumentShare,
  DocumentStatus,
} from '@/api/document/model';

export const documentStatusMeta: Record<
  DocumentStatus,
  { color: string; label: string }
> = {
  Archived: { color: 'default', label: '已归档' },
  Draft: { color: 'gold', label: '草稿' },
  Published: { color: 'green', label: '已发布' },
};

/** 状态展示兜底：未知/脏数据不抛异常，原样展示。 */
export function documentStatusTag(status: string): {
  color: string;
  label: string;
} {
  const meta = documentStatusMeta[status as DocumentStatus];
  return meta ?? { color: 'default', label: status || '-' };
}

export function formatFileSize(bytes: number | string): string {
  const value = Number(bytes);
  if (!Number.isFinite(value) || value <= 0) {
    return '0 B';
  }
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  const index = Math.min(
    Math.floor(Math.log(value) / Math.log(1024)),
    units.length - 1,
  );
  const size = value / 1024 ** index;
  return `${
    size >= 10 || index === 0 ? Math.round(size) : size.toFixed(1)
  } ${units[index]}`;
}

export function documentDownloadName(name: string, suffix: string): string {
  const normalized = suffix.trim().toLowerCase();
  if (!normalized) {
    return name;
  }
  const extension = normalized.startsWith('.') ? normalized : `.${normalized}`;
  return name.toLowerCase().endsWith(extension) ? name : `${name}${extension}`;
}

function sortCategories(categories: DocumentCategory[]) {
  return categories.sort(
    (left, right) =>
      left.sort - right.sort || left.name.localeCompare(right.name, 'zh-CN'),
  );
}

export function buildCategoryTree(
  categories: DocumentCategory[],
): DocumentCategory[] {
  const nodes = new Map<string, DocumentCategory>();
  for (const category of categories) {
    nodes.set(String(category.id), {
      ...category,
      children: category.children?.map((child) => ({ ...child })) ?? [],
    });
  }

  const roots: DocumentCategory[] = [];
  for (const node of nodes.values()) {
    const parent = nodes.get(String(node.parentId));
    if (parent && parent.id !== node.id) {
      parent.children ??= [];
      parent.children.push(node);
    } else {
      roots.push(node);
    }
  }

  function sortTree(rows: DocumentCategory[]) {
    sortCategories(rows);
    for (const row of rows) {
      if (row.children?.length) {
        sortTree(row.children);
      }
    }
  }

  sortTree(roots);
  return roots;
}

export function flattenCategories(
  categories: DocumentCategory[],
): DocumentCategory[] {
  const result: DocumentCategory[] = [];
  const visit = (rows: DocumentCategory[]) => {
    for (const row of rows) {
      result.push(row);
      if (row.children?.length) {
        visit(row.children);
      }
    }
  };
  visit(categories);
  return result;
}

export interface CategorySelectOption {
  children?: CategorySelectOption[];
  label: string;
  value: string;
}

export function categorySelectOptions(
  categories: DocumentCategory[],
): CategorySelectOption[] {
  return categories.map((category) => ({
    children: category.children?.length
      ? categorySelectOptions(category.children)
      : undefined,
    label: category.name,
    value: String(category.id),
  }));
}

export function uniqueStrings(
  values: Array<null | number | string | undefined>,
) {
  return [
    ...new Set(
      values
        .filter(
          (value) =>
            value !== null && value !== undefined && String(value).length > 0,
        )
        .map(String),
    ),
  ];
}

export function getShareState(
  share: Pick<
    DocumentShare,
    | 'expireTime'
    | 'isCancelled'
    | 'isExhausted'
    | 'isExpired'
    | 'maxVisit'
    | 'visitCount'
  >,
  now = Date.now(),
): ComputedDocumentShareStatus {
  if (share.isCancelled) {
    return 'Cancelled';
  }
  const expireTime = share.expireTime
    ? new Date(share.expireTime).getTime()
    : 0;
  if (share.isExpired || (Number.isFinite(expireTime) && expireTime <= now)) {
    return 'Expired';
  }
  if (
    share.isExhausted ||
    (share.maxVisit !== null &&
      share.maxVisit !== undefined &&
      Number(share.visitCount) >= Number(share.maxVisit))
  ) {
    return 'LimitReached';
  }
  return 'Active';
}

export const shareStatusMeta: Record<
  ComputedDocumentShareStatus,
  { color: string; label: string }
> = {
  Active: { color: 'green', label: '有效' },
  Cancelled: { color: 'default', label: '已取消' },
  Expired: { color: 'orange', label: '已过期' },
  LimitReached: { color: 'red', label: '已达上限' },
};

export function maskShareCode(code: string): string {
  if (code.length <= 8) {
    return '****';
  }
  return `${code.slice(0, 4)}****${code.slice(-4)}`;
}

export function errorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message ? error.message : fallback;
}
