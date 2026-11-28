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
  const allStores = (pinia as any)._s as Map<
    string,
    { $id?: string; $reset?: () => void }
  >;
  for (const [, store] of allStores) {
    try {
      store.$reset?.();
    } catch (error) {
      // setup 语法 store 未实现 $reset 时 pinia 会抛错；单个 store 失败不得中断整轮重置，
      // 否则退出/会话失效会在跳转登录页之前被拦下（表现为"点退出没反应"）。
      console.warn(
        `[stores] Store "${store.$id ?? 'unknown'}" 不支持 $reset，已跳过`,
        error,
      );
    }
  }
}

export function createStoreController(clearSession: () => void) {
  let pinia: Pinia | undefined;

  return {
    async initStores(app: App, options: InitStoreOptions) {
      pinia = await installStores(app, options);
      return pinia;
    },
    resetAllStores() {
      clearSession();
      resetPiniaStores(pinia);
    },
  };
}
