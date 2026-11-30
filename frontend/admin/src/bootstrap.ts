import { createApp, watchEffect } from 'vue';

import { registerAccessDirective } from '@/components/access';
import { setupGlobalComponent } from '@/components/global';
import { registerLoadingDirective } from '@/components/loading';
import { preferences, preferencesManager } from '@/core/preferences';
import { $t, localeRuntime, setupI18n } from '@/locales';
import { appStorage } from '@/runtime-storage';
import { initStores, useAccessStore } from '@/stores';
import { getDictOptions } from '@/utils/dict';
import { preferenceManagerKey } from '@mud/core/preferences';
import { dictOptionsResolverKey } from '@mud/ui/business/search-form';
import { setVxePreferenceManager } from '@mud/ui/grid/bootstrap';
import { localeRuntimeKey } from '@mud/ui/locales';
import { initGlobalPopupContext } from '@mud/ui/theme';
import { useTitle } from '@vueuse/core';

import App from './app.vue';
import { router } from './router';

import '@mud/styles';

import '@mud/styles/antdv.css';

async function bootstrap(namespace: string) {
  const app = createApp(App);
  app.provide(preferenceManagerKey, preferencesManager);
  setVxePreferenceManager(preferencesManager);
  app.provide(localeRuntimeKey, localeRuntime);
  // 共享业务件的字典取数器：取数 + 缓存由应用提供
  app.provide(dictOptionsResolverKey, (name: string) => getDictOptions(name));

  // 全局组件
  setupGlobalComponent(app);
  // 注册v-loading指令
  registerLoadingDirective(app, {
    loading: 'loading', // 在这里可以自定义指令名称，也可以明确提供false表示不注册这个指令
    spinning: 'spinning',
  });

  // 国际化 i18n 配置
  await setupI18n(app, {
    defaultLocale: preferences.app.locale,
    missingWarn: import.meta.env.DEV,
  });

  // 配置 pinia-tore
  await initStores(app, { namespace, storage: appStorage });

  // 安装权限指令
  registerAccessDirective(app, useAccessStore);

  // 初始化全局弹窗方法(静态API fallback, 防止路由守卫中访问undefined)
  initGlobalPopupContext();

  // 配置路由及路由守卫
  app.use(router);

  // 动态更新标题
  watchEffect(() => {
    if (preferences.app.dynamicTitle) {
      const routeTitle = router.currentRoute.value.meta?.title;
      const pageTitle =
        (routeTitle ? `${$t(routeTitle)} - ` : '') + preferences.app.name;
      useTitle(pageTitle);
    }
  });

  app.mount('#app');
}

export { bootstrap };
