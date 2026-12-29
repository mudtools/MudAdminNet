import { useI18n as useVueI18n } from 'vue-i18n';

export { localeRuntimeKey, useLocaleRuntime } from './context.js';
export {
  createLocaleRuntime,
  getLocaleMessages,
  loadLocalesMap,
  loadLocalesMapFromDir,
  type LocaleRuntime,
} from './i18n';
export type {
  ImportLocaleFn,
  LoadMessageFn,
  LocaleSetupOptions,
  SupportedLanguagesType,
} from './typing';
export { I18nT, useI18n } from 'vue-i18n';
export type { Locale } from 'vue-i18n';

/**
 * 平台翻译函数签名：i18n 词条键由后端菜单 / 种子数据驱动，无法在编译期枚举，
 * 统一收敛为字符串键，避免各端重复 `as unknown as` 断言。
 */
export type MudTranslate = (
  key: string,
  params?: Record<string, unknown>,
) => string;

/**
 * 类型友好的 useI18n 包装：仅把 t 收敛为宽松字符串键签名，
 * 其余 Composer 能力（locale / availableLocales / d / n 等）原样透传。
 */
export function useMudI18n() {
  const composer = useVueI18n();
  const t = composer.t as unknown as MudTranslate;
  return { ...composer, t };
}
