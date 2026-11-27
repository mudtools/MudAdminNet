import { defineOverridesPreferences } from '@/core/preferences';

import { BIZ_APP_NAME, BIZ_HOME_PATH } from './config';

export const overridesPreferences = defineOverridesPreferences({
  app: {
    defaultHomePath: BIZ_HOME_PATH,
    enableCheckUpdates: false,
    enablePreferences: false,
    locale: 'zh-CN',
    loginExpiredMode: 'page',
    name: BIZ_APP_NAME,
  },
  navigation: {
    split: false,
  },
  tabbar: {
    enable: false,
    persist: false,
  },
  theme: {
    mode: 'light',
  },
  widget: {
    fullscreen: false,
    globalSearch: false,
    languageToggle: false,
    lockScreen: false,
    notification: true,
    refresh: true,
    sidebarToggle: true,
    themeToggle: true,
  },
});
