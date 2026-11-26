import type { RuntimeStorage } from '@mud/core';
import type { Pinia } from 'pinia';

import type { App } from 'vue';

import { createPinia } from 'pinia';

export interface InitStoreOptions {
  namespace: string;
  storage: RuntimeStorage;
}

export async function installStores(app: App, options: InitStoreOptions) {
  const { createPersistedState } = await import('pinia-plugin-persistedstate');
  const pinia = createPinia();
  const { namespace, storage } = options;
  pinia.use(
    createPersistedState({
      key: (storeKey) => `${namespace}-${storeKey}`,
      storage,
    }),
  );
  app.use(pinia);
  return pinia;
}

export function resetPiniaStores(pinia: Pinia | undefined) {
  if (!pinia) {
    return;
  }
  const allStores = (pinia as any)._s;
  for (const [_key, store] of allStores) {
    store.$reset();
  }
}
