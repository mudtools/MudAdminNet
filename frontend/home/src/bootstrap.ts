import type { App as VueApp } from 'vue';

import { createApp, watchEffect } from 'vue';

import { getDictVersion } from '@/api/core/dict';
import { BIZ_NAMESPACE } from '@/config';
import { preferences, preferencesManager } from '@/core/preferences';
import { $t, localeRuntime, setupI18n } from '@/locales';
import { runtime } from '@/runtime';
import { appStorage } from '@/runtime-storage';
import { initStores, useAccessStore, useAuthStore } from '@/stores';
import { getDictOptions } from '@/utils/dict';
import { createPlatformErrorHandler } from '@mud/core';
import { preferenceManagerKey } from '@mud/core/preferences';
import { registerAccessDirective } from '@mud/shell/access';
import { startDictVersionSync } from '@mud/stores';
import { setupGlobalComponent } from '@mud/ui/business/global';
import { dictOptionsResolverKey } from '@mud/ui/business/search-form';
import { registerLoadingDirective } from '@mud/ui/loading';
import { localeRuntimeKey } from '@mud/ui/locales';
import { initGlobalPopupContext } from '@mud/ui/theme';
import { useTitle } from '@vueuse/core';
import { message } from 'antdv-next';

import RootApp from './app.vue';
import { router } from './router';

import '@mud/styles';

import '@mud/styles/antdv.css';

async function bootstrap() {
  const app: VueApp = createApp(RootApp);
  app.provide(preferenceManagerKey, preferencesManager);
  app.provide(localeRuntimeKey, localeRuntime);
  // 共享业务组件（SearchForm 字典字段）的取数器
  app.provide(dictOptionsResolverKey, (name: string) => getDictOptions(name));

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

  // 字典版本轻量校验：SSE 广播之外的兜底（断线窗口、广播丢失）
  startDictVersionSync({
    fetcher: getDictVersion,
    isEnabled: () => Boolean(runtime.session.accessToken),
  });

  // access_token 静默续期后把新令牌同步进 store：
  // SSE / 推送连接监听的是 store 里的令牌，不同步就会拿旧令牌重连并被服务端拒绝。
  const accessStore = useAccessStore();
  runtime.setTokenRefreshedHandler?.(() => {
    accessStore.syncAccessToken();
  });

  // 安装权限指令（依赖 pinia 已初始化）
  registerAccessDirective(app, useAccessStore);

  // 初始化全局弹窗方法(静态API fallback, 防止路由守卫中访问undefined)
  initGlobalPopupContext();

  app.use(router);

  // 平台级错误码（维护 / 会话撤销 / 版本过低 / 域不匹配 / 入口无权限）
  runtime.setPlatformErrorHandler?.(
    createPlatformErrorHandler({
      forbidden: () => {
        void router.replace({ path: '/403' });
      },
      notify: (content) => {
        message.warning(content);
      },
      signOut: (notice) => useAuthStore().clearExpiredSession(notice),
    }),
  );

  // 动态更新标题（与管理端一致）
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
