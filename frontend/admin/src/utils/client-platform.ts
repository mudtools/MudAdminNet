import { $t } from '@/locales';
import { CLIENT_IDS } from '@mud/foundation';

/** 内置三端客户端标识 → 平台名称 i18n 键（管理端各页面共用唯一映射） */
export const CLIENT_PLATFORM_LABEL_KEYS: Record<string, string> = {
  [CLIENT_IDS.admin]: 'pages.common.platformAdmin',
  [CLIENT_IDS.biz]: 'pages.common.platformBiz',
  [CLIENT_IDS.app]: 'pages.common.platformApp',
};

/** 平台筛选选项（label 使用 i18n 键，由 SearchForm 统一翻译） */
export const CLIENT_PLATFORM_OPTIONS = [
  { label: 'pages.common.platformAdmin', value: CLIENT_IDS.admin },
  { label: 'pages.common.platformBiz', value: CLIENT_IDS.biz },
  { label: 'pages.common.platformApp', value: CLIENT_IDS.app },
];

/** 解析平台可读名称：内置三端映射为 i18n 名称，未知客户端回退原始标识。 */
export function resolveClientPlatformLabel(
  clientKey: null | string | undefined,
  t: (key: string) => string = $t,
): string {
  if (!clientKey) {
    return '-';
  }
  const key = CLIENT_PLATFORM_LABEL_KEYS[clientKey];
  return key ? t(key) : clientKey;
}
