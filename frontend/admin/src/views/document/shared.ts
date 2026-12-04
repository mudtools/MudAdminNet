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

const documentFileTypeColors: Record<string, string> = {
  csv: 'green',
  doc: 'blue',
  docx: 'blue',
  gif: 'cyan',
  jpeg: 'cyan',
  jpg: 'cyan',
  md: 'default',
  pdf: 'red',
  png: 'cyan',
  ppt: 'orange',
  pptx: 'orange',
  rar: 'purple',
  svg: 'cyan',
  txt: 'default',
  webp: 'cyan',
  xls: 'green',
  xlsx: 'green',
  zip: 'purple',
};

const documentFileTypeSurfaces: Record<string, string> = {
  blue: 'bg-blue-500/10',
  cyan: 'bg-cyan-500/10',
  default: 'bg-muted',
  green: 'bg-emerald-500/10',
  orange: 'bg-orange-500/10',
  purple: 'bg-violet-500/10',
  red: 'bg-red-500/10',
};

/** 文件类型徽标：后缀归一化后按常用办公类型着色，未知类型回落到默认色。 */
export function documentFileTypeMeta(fileSuffix?: null | string): {
  color: string;
  label: string;
  surface: string;
} {
  const suffix = (fileSuffix ?? '').replace(/^\./, '').trim().toLowerCase();
  const color = documentFileTypeColors[suffix] ?? 'default';
  return {
    color,
    label: suffix ? suffix.toUpperCase() : 'FILE',
    surface: documentFileTypeSurfaces[color] ?? 'bg-muted',
  };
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

/**
 * 预览弹窗标题栏展示的文档信息：文件名 + 「类型 · 体积」摘要。
 * 体积未知时不拼接空值，避免出现「xlsx · 」这类残缺文案。
 */
export function documentPreviewHeaderInfo(
  fileName: string,
  fileSuffix?: string,
  fileSize?: number | string,
): { fileName: string; meta: string } {
  const extension = fileName.includes('.') ? fileName.split('.').pop() : '';
  const suffix = (fileSuffix || extension || '')
    .replace(/^\./, '')
    .toLowerCase();
  const size =
    fileSize === undefined || fileSize === null ? '' : formatFileSize(fileSize);
  return {
    fileName,
    meta: [suffix || '未知类型', size].filter(Boolean).join(' · '),
  };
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
  /** 分类图标（iconify 名，形如 mdi:file-word-outline） */
  icon?: null | string;
  label: string;
  value: string;
}

/**
 * 排除指定分类及其整棵子树。
 * 分类下拉用于「选择上级分类」或「排除自身」场景，避免把节点挂到自己的下级。
 */
export function excludeCategorySubtree(
  categories: DocumentCategory[],
  excludeId?: null | string,
): DocumentCategory[] {
  if (excludeId === null || excludeId === undefined || excludeId === '') {
    return categories;
  }
  const excluded = String(excludeId);
  const filter = (rows: DocumentCategory[]): DocumentCategory[] =>
    rows
      .filter((row) => String(row.id) !== excluded)
      .map((row) =>
        row.children?.length ? { ...row, children: filter(row.children) } : row,
      );
  return filter(categories);
}

export function categorySelectOptions(
  categories: DocumentCategory[],
): CategorySelectOption[] {
  return categories.map((category) => ({
    children: category.children?.length
      ? categorySelectOptions(category.children)
      : undefined,
    icon: category.icon ?? null,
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

/**
 * 分享落地页地址：由部署基址 + 静态路由 `/s/:code` 组成。
 * 生产基址为 `/admin/`，开发为 `/`；不再用当前页面 hash 猜测，避免在非分享页复制出错。
 */
export function buildShareUrl(code: string): string {
  const base = import.meta.env.VITE_BASE || '/';
  const normalized = base.endsWith('/') ? base : `${base}/`;
  return `${window.location.origin}${normalized}s/${code}`;
}

export function errorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message ? error.message : fallback;
}
