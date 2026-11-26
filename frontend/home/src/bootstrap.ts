import type { App as VueApp } from 'vue';

import { createApp } from 'vue';

import { BIZ_NAMESPACE } from '@/config';
import { preferences, preferencesManager } from '@/core/preferences';
import { localeRuntime, setupI18n } from '@/locales';
import { appStorage } from '@/runtime-storage';
import { initStores } from '@/stores';
import { preferenceManagerKey } from '@mud/core/preferences';
import { localeRuntimeKey } from '@mud/ui/locales';

import RootApp from './app.vue';
import { router } from './router';

import '@mud/styles';

import '@mud/styles/antdv.css';

async function bootstrap() {
  const app: VueApp = createApp(RootApp);
  app.provide(preferenceManagerKey, preferencesManager);
  app.provide(localeRuntimeKey, localeRuntime);

  await setupI18n(app, {
    defaultLocale: preferences.app.locale,
    missingWarn: import.meta.env.DEV,
  });
  await initStores(app, { namespace: BIZ_NAMESPACE, storage: appStorage });

  app.use(router);
  app.mount('#app');
}

export { bootstrap };
