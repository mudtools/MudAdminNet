import type { ComputedDocumentShareStatus } from '@/api/document/model';
import type { FormatDate } from '@mud/foundation';

import { BusinessException } from '@mud/contracts/http';
import { buildShareUrl as build } from '@mud/documents/share';

export * from '@mud/foundation/document';

/** 分享状态取值：由列表布尔字段实时推导，展示文案统一走 i18n。 */
export const SHARE_STATUSES = [
  'Active',
  'Cancelled',
  'Expired',
  'LimitReached',
] as const;

export function shareStatusLabel(state: ComputedDocumentShareStatus): string {
  switch (state) {
    case 'Active':
      return 'pages.document.share.statusActive';
    case 'Cancelled':
      return 'pages.document.share.statusCancelled';
    case 'Expired':
      return 'pages.document.share.statusExpired';
    case 'LimitReached':
      return 'pages.document.share.statusLimitReached';
    default:
      return state;
  }
}

/**
 * 分享落地页地址：部署基址由管理端构建环境提供。
 * 生产基址为 `/admin/`，开发为 `/`；不再用当前页面 hash 猜测，避免在非分享页复制出错。
 */
export function buildShareUrl(code: string): string {
  return build(import.meta.env.VITE_BASE || '/', code);
}

export function errorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message ? error.message : fallback;
}

/** 「文档仍被知识库引用」稳定错误码；前后端以 ErrorCodes 单一来源约定。 */
export const KNOWLEDGE_REFERENCE_ERROR_CODE = 'DOCUMENT_KNOWLEDGE_REFERENCE';

/** 知识库引用阻断判定：仅认后端回传的错误码，避免依赖文案匹配。 */
export function isKnowledgeReferenceError(error: unknown): boolean {
  return (
    error instanceof BusinessException &&
    error.errorCode === KNOWLEDGE_REFERENCE_ERROR_CODE
  );
}

/**
 * 搜索表单原始值契约：各页字段不同，公共字段给出确定类型，
 * 其余字段走索引签名按 unknown 处理，读取方需自行收窄。
 */
export interface DocumentSearchValues {
  action?: string;
  categoryId?: string;
  documentId?: string;
  documentName?: string;
  keyword?: string;
  range?: [FormatDate, FormatDate] | null;
  shareCode?: string;
  status?: string;
  userId?: string;
  [key: string]: unknown;
}
