import { getCurrentLocale, $t as t } from '@/locales';

export function formatDateTime(value?: null | number | string) {
  if (value === null || value === undefined || value === '') return '-';
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? value
    : date.toLocaleString(getCurrentLocale(), { hour12: false });
}

export function displayValue(value: unknown): string {
  if (value === null || value === undefined || value === '') return '-';
  if (typeof value === 'boolean')
    return value ? t('pages.app.common.yes') : t('pages.app.common.no');
  if (Array.isArray(value)) {
    return value.length
      ? value
          .map((item) => displayValue(item))
          .join(t('pages.app.runtime.format.arraySeparator'))
      : '-';
  }
  if (typeof value === 'object') {
    // 表单子表/明细行按「键：值」展开，直接 JSON.stringify 会把代码味道甩给用户
    const entries = Object.entries(value as Record<string, unknown>).filter(
      ([, item]) => item !== null && item !== undefined && item !== '',
    );
    return entries.length
      ? entries
          .map(
            ([key, item]) =>
              `${key}${t('pages.app.runtime.format.objectPairSeparator')}${displayValue(item)}`,
          )
          .join(t('pages.app.runtime.format.objectEntrySeparator'))
      : '-';
  }
  return String(value);
}

export function formatBytes(size?: number) {
  // 未上报大小时返回空串（不占位），0 字节仍要显示出来
  if (size === undefined || size === null || size < 0) return '';
  if (size < 1024) return `${size} B`;
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} KB`;
  return `${(size / 1024 / 1024).toFixed(1)} MB`;
}

export function safeHttpUrl(value?: null | string) {
  if (!value) return undefined;
  try {
    const url = new URL(value, window.location.origin);
    return ['http:', 'https:'].includes(url.protocol) ? url.href : undefined;
  } catch {
    return undefined;
  }
}
