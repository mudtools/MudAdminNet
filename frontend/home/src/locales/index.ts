import type {
  LocaleSetupOptions,
  SupportedLanguagesType,
} from '@mud/ui/locales';

import type { App } from 'vue';

import { CORE_NAMESPACES, END_NAMESPACES } from '@mud/foundation/i18n';
import { createLocaleRuntime, getLocaleMessages } from '@mud/ui/locales';

/** 业务端只加载公共词条与自己的页面词条，避免把管理端页面词条打进产物。 */
const HOME_NAMESPACES = [...CORE_NAMESPACES, ...END_NAMESPACES.home];

export const localeRuntime = createLocaleRuntime({
  namespaces: HOME_NAMESPACES,
});

export const { $t, antdLocale, i18n } = localeRuntime;

/** 业务工作台与其它端共用 `@mud/foundation` 的语言包，避免各端各存一份文案。 */
async function loadMessages(lang: SupportedLanguagesType) {
  const shared = await getLocaleMessages(lang, {
    namespaces: HOME_NAMESPACES,
  });
  return { ...(shared?.default ?? {}) } as Record<string, string>;
}

export function setupI18n(app: App, options: LocaleSetupOptions = {}) {
  return localeRuntime.setupI18n(app, {
    ...options,
    loadMessages,
  });
}

export { I18nT, useI18n } from '@mud/ui/locales';
