export * from '@mud/foundation/document';

import { buildShareUrl as build } from '@mud/documents/share';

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
