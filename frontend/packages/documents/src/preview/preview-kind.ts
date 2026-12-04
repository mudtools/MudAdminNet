import {
  DEFAULT_PREVIEW_MAX_BYTES,
  TEXT_PREVIEW_EXTENSIONS,
} from '@mud/foundation/document';

export type DocumentPreviewKind =
  | 'docx'
  | 'excel'
  | 'legacy-excel'
  | 'pdf'
  | 'pptx'
  | 'text'
  | 'unsupported';

/** 归一化文件后缀：`markdown` 统一按 `md` 处理。 */
export function normalizeDocumentSuffix(
  fileName?: null | string,
  fileSuffix?: null | string,
): string {
  const value = (fileSuffix || fileName?.split('.').pop() || '')
    .replace(/^\./, '')
    .trim()
    .toLowerCase();
  return value === 'markdown' ? 'md' : value;
}

/** 根据文件名/后缀判断预览渲染器类型。 */
export function resolveDocumentPreviewKind(
  fileName?: null | string,
  fileSuffix?: null | string,
): DocumentPreviewKind {
  const suffix = normalizeDocumentSuffix(fileName, fileSuffix);
  switch (suffix) {
    case 'docx': {
      return 'docx';
    }
    case 'pdf': {
      return 'pdf';
    }
    case 'pptx': {
      return 'pptx';
    }
    case 'xls': {
      return 'legacy-excel';
    }
    case 'xlsm':
    case 'xlsx': {
      return 'excel';
    }
    default: {
      return TEXT_PREVIEW_EXTENSIONS.has(suffix) ? 'text' : 'unsupported';
    }
  }
}

/** 文件是否超过在线预览阈值。 */
export function isDocumentPreviewTooLarge(fileSize?: null | number | string) {
  return fileSize !== undefined && fileSize !== null
    ? Number(fileSize) > DEFAULT_PREVIEW_MAX_BYTES
    : false;
}
