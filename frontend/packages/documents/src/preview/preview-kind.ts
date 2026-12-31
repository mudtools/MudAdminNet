import {
  DEFAULT_PREVIEW_MAX_BYTES,
  IMAGE_PREVIEW_EXTENSIONS,
  normalizeDocumentSuffix,
  TEXT_PREVIEW_EXTENSIONS,
} from '@mud/foundation/document';

export type DocumentPreviewKind =
  | 'docx'
  | 'excel'
  | 'image'
  | 'legacy-excel'
  | 'pdf'
  | 'pptx'
  | 'text'
  | 'unsupported';

export { normalizeDocumentSuffix };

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
      if (IMAGE_PREVIEW_EXTENSIONS.has(suffix)) {
        return 'image';
      }
      return TEXT_PREVIEW_EXTENSIONS.has(suffix) ? 'text' : 'unsupported';
    }
  }
}

/** 文件是否超过在线预览阈值。 */
export function isDocumentPreviewTooLarge(fileSize?: null | number | string) {
  if (fileSize === undefined || fileSize === null) {
    return false;
  }
  const bytes = Number(fileSize);
  return Number.isFinite(bytes) && bytes > DEFAULT_PREVIEW_MAX_BYTES;
}
