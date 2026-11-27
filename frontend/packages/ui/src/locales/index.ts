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
