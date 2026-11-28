import type { App as VueApp } from 'vue';

import { createApp } from 'vue';

import { BIZ_NAMESPACE } from '@/config';
import { preferences, preferencesManager } from '@/core/preferences';
import { localeRuntime, setupI18n } from '@/locales';
import { appStorage } from '@/runtime-storage';
import { initStores, useAccessStore } from '@/stores';
import { preferenceManagerKey } from '@mud/core/preferences';
import { registerAccessDirective } from '@mud/shell/access';
import { setupGlobalComponent } from '@mud/ui/business/global';
import { registerLoadingDirective } from '@mud/ui/loading';
import { localeRuntimeKey } from '@mud/ui/locales';
import { initGlobalPopupContext } from '@mud/ui/theme';

import RootApp from './app.vue';
import { router } from './router';

import '@mud/styles';

import '@mud/styles/antdv.css';

async function bootstrap() {
  const app: VueApp = createApp(RootApp);
  app.provide(preferenceManagerKey, preferencesManager);
  app.provide(localeRuntimeKey, localeRuntime);

  // 全局组件与指令（与管理端同源）
  setupGlobalComponent(app);
  registerLoadingDirective(app, {
    loading: 'loading',
    spinning: 'spinning',
  });

  await setupI18n(app, {
    defaultLocale: preferences.app.locale,
    missingWarn: import.meta.env.DEV,
  });
  await initStores(app, { namespace: BIZ_NAMESPACE, storage: appStorage });

  // 安装权限指令（依赖 pinia 已初始化）
  registerAccessDirective(app, useAccessStore);

  // 初始化全局弹窗方法(静态API fallback, 防止路由守卫中访问undefined)
  initGlobalPopupContext();

  app.use(router);
  app.mount('#app');
}

export { bootstrap };
