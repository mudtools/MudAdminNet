import type { LocaleMessagesOptions } from '@mud/foundation/i18n';
import type { Locale as AntdLocale } from 'antdv-next/dist/locale/index';

import type { App, Ref } from 'vue';
import type { Composer, I18n, Locale } from 'vue-i18n';

import type {
  ImportLocaleFn,
  LoadMessageFn,
  LocaleSetupOptions,
  SupportedLanguagesType,
} from './typing';

import { ref, unref } from 'vue';
import { createI18n } from 'vue-i18n';

import { getLocaleMessages as loadSharedLocaleMessages } from '@mud/foundation/i18n';
import antdEnLocale from 'antdv-next/locale/en_US';
import antdDefaultLocale from 'antdv-next/locale/zh_CN';
import dayjs from 'dayjs';

/** 语言包文件由 `@mud/foundation` 统一提供，三端共用同一份文案。 */
function createLocalesMap(options: LocaleMessagesOptions) {
  return {
    'en-US': () =>
      loadSharedLocaleMessages('en-US', options) as unknown as Promise<{
        default: Record<string, string>;
      }>,
    'zh-CN': () =>
      loadSharedLocaleMessages('zh-CN', options) as unknown as Promise<{
        default: Record<string, string>;
      }>,
  } satisfies Record<Locale, ImportLocaleFn>;
}

type LocaleI18n = I18n<
  Record<string, unknown>,
  Record<string, unknown>,
  Record<string, unknown>,
  string,
  false
> & {
  global: Composer;
};

export interface LocaleRuntime {
  $t: Composer['t'];
  $te: Composer['te'];
  antdLocale: Ref<AntdLocale>;
  i18n: LocaleI18n;
  loadLocaleMessages: (lang: SupportedLanguagesType) => Promise<void>;
  setupI18n: (app: App, options?: LocaleSetupOptions) => Promise<void>;
}

/** 端侧可只加载自己需要的命名空间，避免把其它端的页面词条打进产物。 */
export interface LocaleRuntimeOptions {
  namespaces?: readonly string[];
}

function loadLocalesMap(modules: Record<string, () => Promise<unknown>>) {
  const localesMap: Record<Locale, ImportLocaleFn> = {};

  for (const [path, loadLocale] of Object.entries(modules)) {
    const key = path.match(/([\w-]*)\.(json)/)?.[1];
    if (key) {
      localesMap[key] = loadLocale as ImportLocaleFn;
    }
  }
  return localesMap;
}

function loadLocalesMapFromDir(
  regexp: RegExp,
  modules: Record<string, () => Promise<unknown>>,
): Record<Locale, ImportLocaleFn> {
  const localesRaw: Record<Locale, Record<string, () => Promise<unknown>>> = {};
  const localesMap: Record<Locale, ImportLocaleFn> = {};

  for (const path in modules) {
    const match = path.match(regexp);
    if (match) {
      const [_, locale, fileName] = match;
      if (locale && fileName) {
        if (!localesRaw[locale]) {
          localesRaw[locale] = {};
        }
        if (modules[path]) {
          localesRaw[locale][fileName] = modules[path];
        }
      }
    }
  }

  for (const [locale, files] of Object.entries(localesRaw)) {
    localesMap[locale] = async () => {
      const messages: Record<string, unknown> = {};
      for (const [fileName, importFn] of Object.entries(files)) {
        const loaded = (await importFn()) as { default?: unknown };
        messages[fileName] = loaded?.default;
      }
      return { default: messages } as { default: Record<string, string> };
    };
  }

  return localesMap;
}

function createLocaleRuntime(
  options: LocaleRuntimeOptions = {},
): LocaleRuntime {
  const runtimeLocalesMap = createLocalesMap(options);
  const i18n = createI18n({
    fallbackLocale: 'zh-CN',
    globalInjection: true,
    legacy: false,
    locale: '',
    messages: {},
    // 菜单名/自定义文案会以中文作为兜底 key 传入 t()，关闭告警避免控制台噪音
    missingWarn: false,
    fallbackWarn: false,
  }) as unknown as LocaleI18n;
  const antdLocale = ref<AntdLocale>(antdDefaultLocale);
  let loadMessages: LoadMessageFn = async () => ({});
  /** 语言切换代次：快速连续切换时只采纳最后一次加载结果 */
  let loadSeq = 0;

  function setI18nLanguage(locale: Locale) {
    i18n.global.locale.value = locale;
    if (typeof document !== 'undefined') {
      document.querySelector('html')?.setAttribute('lang', locale);
    }
  }

  function getLocaleMessages(lang: SupportedLanguagesType) {
    return runtimeLocalesMap[lang]?.();
  }

  async function loadDayjsLocale(lang: SupportedLanguagesType) {
    let locale;
    switch (lang) {
      case 'en-US': {
        locale = await import('dayjs/locale/en');
        break;
      }
      case 'zh-CN': {
        locale = await import('dayjs/locale/zh-cn');
        break;
      }
      default: {
        locale = await import('dayjs/locale/en');
      }
    }

    if (locale) {
      dayjs.locale(locale);
    } else {
      console.error(`Failed to load dayjs locale for ${lang}`);
    }
  }

  async function loadAntdLocale(lang: SupportedLanguagesType) {
    switch (lang) {
      case 'en-US': {
        antdLocale.value = antdEnLocale;
        break;
      }
      case 'zh-CN': {
        antdLocale.value = antdDefaultLocale;
        break;
      }
    }
  }

  /** 默认语言包实现；第三方组件库语言由 `loadLocaleMessages` 统一联动，端侧自定义 `loadMessages` 不会丢失。 */
  async function loadDefaultMessages(lang: SupportedLanguagesType) {
    const appLocaleMessages = await getLocaleMessages(lang);
    return appLocaleMessages?.default;
  }

  async function loadLocaleMessages(lang: SupportedLanguagesType) {
    const seq = ++loadSeq;
    if (unref(i18n.global.locale) === lang) {
      if (seq === loadSeq) {
        setI18nLanguage(lang);
      }
      return;
    }

    const message = await runtimeLocalesMap[lang]?.();
    if (seq !== loadSeq) {
      return;
    }
    if (message?.default) {
      i18n.global.setLocaleMessage(lang, message.default);
    }

    const [mergeMessage] = await Promise.all([
      loadMessages(lang),
      loadDayjsLocale(lang),
    ]);
    if (seq !== loadSeq) {
      return;
    }
    i18n.global.mergeLocaleMessage(lang, mergeMessage);
    await loadAntdLocale(lang);
    if (seq !== loadSeq) {
      return;
    }
    setI18nLanguage(lang);
  }

  async function setupCoreI18n(app: App, options: LocaleSetupOptions = {}) {
    const { defaultLocale = 'zh-CN' } = options;
    loadMessages = options.loadMessages || loadDefaultMessages;
    app.use(i18n);
    await loadLocaleMessages(defaultLocale);
    i18n.global.setMissingHandler((locale, key) => {
      if (options.missingWarn && key.includes('.')) {
        console.warn(
          `[intlify] Not found '${key}' key in '${locale}' locale messages.`,
        );
      }
    });
  }

  return {
    $t: i18n.global.t,
    $te: i18n.global.te,
    antdLocale,
    i18n,
    loadLocaleMessages,
    setupI18n: setupCoreI18n,
  };
}

function getLocaleMessages(
  lang: SupportedLanguagesType,
  options?: LocaleMessagesOptions,
) {
  return loadSharedLocaleMessages(lang, options) as unknown as Promise<
    undefined | { default: Record<string, string> }
  >;
}

export {
  createLocaleRuntime,
  getLocaleMessages,
  loadLocalesMap,
  loadLocalesMapFromDir,
};
