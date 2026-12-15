import type { InitStoreOptions } from '@mud/stores';
import type { Pinia } from 'pinia';

import type { App } from 'vue';

import { runtime } from '@/runtime';
import { clearSelectorCache } from '@mud/selectors';
import { installStores, resetPiniaStores } from '@mud/stores';

let pinia: Pinia | undefined;

export type { InitStoreOptions };

export async function initStores(app: App, options: InitStoreOptions) {
  pinia = await installStores(app, options);
  return pinia;
}

export async function resetAllStores() {
  runtime.session.clear();
  clearSelectorCache();
  const { resetRoutes } = await import('@/router');
  resetRoutes();
  resetPiniaStores(pinia);
}
