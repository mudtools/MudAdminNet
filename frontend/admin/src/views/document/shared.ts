import type { ComputedDocumentShareStatus } from '@/api/document/model';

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
