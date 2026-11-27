import type { LocaleSetupOptions } from '@mud/ui/locales';

import type { App } from 'vue';

import { createLocaleRuntime } from '@mud/ui/locales';

export const localeRuntime = createLocaleRuntime();

export const { $t, $te, antdLocale, i18n, loadLocaleMessages } = localeRuntime;

export function setupI18n(app: App, options: LocaleSetupOptions = {}) {
  return localeRuntime.setupI18n(app, options);
}

export {
  I18nT,
  type ImportLocaleFn,
  loadLocalesMap,
  loadLocalesMapFromDir,
  type LoadMessageFn,
  type Locale,
  type LocaleRuntime,
  type SupportedLanguagesType,
  useI18n,
} from '@mud/ui/locales';
