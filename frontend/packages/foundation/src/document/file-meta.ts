import type { DocumentStatus } from '@mud/contracts/document';

/** 文档状态展示元数据；未知状态由 `documentStatusTag` 兜底。 */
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

/** 把字节数格式化为人类可读体积；非法值统一回退 `0 B`。 */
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

/** 补全下载文件后缀，避免后端名称缺后缀时保存成无类型文件。 */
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
