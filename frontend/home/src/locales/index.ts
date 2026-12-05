import type {
  LocaleSetupOptions,
  SupportedLanguagesType,
} from '@mud/ui/locales';

import type { App } from 'vue';

import { createLocaleRuntime, getLocaleMessages } from '@mud/ui/locales';

export const localeRuntime = createLocaleRuntime();

export const { $t, antdLocale, i18n } = localeRuntime;

/** 业务工作台与其它端共用 `@mud/foundation` 的语言包，避免各端各存一份文案。 */
async function loadMessages(lang: SupportedLanguagesType) {
  const shared = await getLocaleMessages(lang);
  return { ...(shared?.default ?? {}) } as Record<string, string>;
}

export function setupI18n(app: App, options: LocaleSetupOptions = {}) {
  return localeRuntime.setupI18n(app, {
    ...options,
    loadMessages,
  });
}

export { I18nT, useI18n } from '@mud/ui/locales';
