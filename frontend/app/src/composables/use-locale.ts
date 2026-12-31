import type { SupportedLanguagesType } from '@mud/foundation/i18n';

import { computed, watch } from 'vue';

import { getPreferenceManager } from '@/core/preferences';
import { loadLocaleMessages } from '@/locales';
import { SUPPORT_LANGUAGES } from '@mud/foundation';

let stopWatch: (() => void) | undefined;

/**
 * 初始化语言：读偏好 → 加载语言包 → 监听偏好变化。
 *
 * 必须在挂载前完成：runtime 的 translate 是同步查表，缺语言包会整体退化为键名。
 */
export async function initAppLocale() {
  const manager = getPreferenceManager();
  await loadLocaleMessages(manager.getPreferences().app.locale);
  // 重复初始化先释放旧监听，避免覆盖 stopWatch 造成 watcher 泄漏
  destroyAppLocale();
  stopWatch = watch(
    () => manager.getPreferences().app.locale,
    (locale) => {
      void loadLocaleMessages(locale);
    },
  );
}

export function destroyAppLocale() {
  stopWatch?.();
  stopWatch = undefined;
}

export function setLocale(locale: SupportedLanguagesType) {
  getPreferenceManager().updatePreferences({ app: { locale } });
}

export function useAppLocale() {
  return {
    locale: computed(() => getPreferenceManager().getPreferences().app.locale),
    options: SUPPORT_LANGUAGES,
    setLocale,
  };
}
