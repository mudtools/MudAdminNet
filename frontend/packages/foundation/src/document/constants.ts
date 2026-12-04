/** 批量操作默认上限：后端策略接口未返回时兜底。 */
export const DEFAULT_BATCH_OPERATION_MAX_COUNT = 50;

/** 批量下载默认总大小上限（200 MiB）。 */
export const DEFAULT_BATCH_DOWNLOAD_MAX_BYTES = 200 * 1024 * 1024;

/** 在线预览默认大小阈值（50 MiB）。 */
export const DEFAULT_PREVIEW_MAX_BYTES = 50 * 1024 * 1024;

/** 可在线以纯文本预览的扩展名。 */
export const TEXT_PREVIEW_EXTENSIONS = new Set([
  'csv',
  'json',
  'log',
  'markdown',
  'md',
  'txt',
  'xml',
]);
