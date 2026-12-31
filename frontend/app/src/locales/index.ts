import type { SupportedLanguagesType } from '@mud/foundation/i18n';

import type { App } from 'vue';

import { createI18n } from 'vue-i18n';

import {
  CORE_NAMESPACES,
  END_NAMESPACES,
  getLocaleMessages,
} from '@mud/foundation/i18n';
import { Locale as VantLocale } from 'vant';
import vantEnUS from 'vant/es/locale/lang/en-US';
import vantZhCN from 'vant/es/locale/lang/zh-CN';

/** 移动端只加载公共词条与自己的页面词条，避免把 PC 端页面词条打进原生包。 */
const APP_NAMESPACES = [...CORE_NAMESPACES, ...END_NAMESPACES.app];

/** Vant 内置语言包：与共享语言包同步切换，避免分页、下拉刷新等组件内文案停在中文。 */
const vantLocales = {
  'en-US': vantEnUS,
  'zh-CN': vantZhCN,
};

/** 语言包由 `@mud/foundation` 统一提供，三端共用同一份文案。 */
const i18n = createI18n({
  fallbackLocale: 'zh-CN',
  fallbackWarn: false,
  globalInjection: true,
  legacy: false,
  locale: 'zh-CN',
  messages: {},
  // 菜单名/后端文案会以中文作为兜底 key 传入 t()，关闭告警避免控制台噪音
  missingWarn: false,
});

let currentLocale: SupportedLanguagesType = 'zh-CN';
/** 语言包加载序号：并发切换时只有最后一次加载允许切换界面语言 */
let localeLoadSequence = 0;

/** runtime 的 getLocale 需要同步读取当前语言。 */
export function getCurrentLocale() {
  return currentLocale;
}

/** 加载共享语言包，并把 vue-i18n、Vant 与 html[lang] 一起切到目标语言。 */
export async function loadLocaleMessages(lang: SupportedLanguagesType) {
  const sequence = ++localeLoadSequence;
  let bundle: undefined | { default?: Record<string, unknown> };
  try {
    bundle = await getLocaleMessages(lang, {
      namespaces: APP_NAMESPACES,
    });
  } catch (error) {
    // 语言包加载失败不得让应用永不挂载：退化为「未命中即返回 key」。
    // i18n-ignore 诊断日志，不进入界面
    console.error(`[i18n] 语言包 ${lang} 加载失败，文案将回退为键名`, error);
  }
  // 慢请求晚到会覆盖用户最新选择的语言，过期加载必须丢弃
  if (sequence !== localeLoadSequence) return;
  if (bundle?.default) {
    i18n.global.setLocaleMessage(lang, bundle.default);
  }
  i18n.global.locale.value = lang;
  VantLocale.use(lang, vantLocales[lang]);
  currentLocale = lang;
  document.documentElement.setAttribute('lang', lang);
}

export function setupI18n(app: App) {
  app.use(i18n);
}

export const $t = i18n.global.t;

export { i18n };
