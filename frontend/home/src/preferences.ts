import { defineOverridesPreferences } from '@/core/preferences';
import { BIZ_APP_SUFFIX } from '@mud/core/branding';

import { BIZ_APP_NAME, BIZ_HOME_PATH } from './config';

/**
 * 业务端偏好覆盖。
 *
 * 只声明产品差异：主题种子色/圆角由 `@mud/core/preferences` 的默认值唯一决定，
 * 这里不再重复声明，避免第二真相源。
 */
export const overridesPreferences = defineOverridesPreferences({
  app: {
    defaultHomePath: BIZ_HOME_PATH,
    enableCheckUpdates: false,
    enablePreferences: true,
    locale: 'zh-CN',
    loginExpiredMode: 'page',
    name: BIZ_APP_NAME,
    subtitle: BIZ_APP_SUFFIX,
  },
  navigation: {
    split: false,
  },
  tabbar: {
    enable: false,
    persist: false,
  },
  widget: {
    fullscreen: true,
    globalSearch: false,
    languageToggle: false,
    lockScreen: true,
    notification: true,
    refresh: true,
    sidebarToggle: true,
    themeToggle: true,
  },
});
