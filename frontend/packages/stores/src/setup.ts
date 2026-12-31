import type { RuntimeStorage } from '@mud/core';
import type { Pinia } from 'pinia';

import type { App } from 'vue';

import { createPinia } from 'pinia';

export interface InitStoreOptions {
  namespace: string;
  storage: RuntimeStorage;
}

interface ResettableStore {
  $id?: string;
  $reset?: () => void;
}

/** 经 Pinia 公开插件接口记录各实例创建的 store，避免读取内部私有注册表 */
const storeRegistry = new WeakMap<Pinia, Set<ResettableStore>>();

export async function installStores(app: App, options: InitStoreOptions) {
  const { createPersistedState } = await import('pinia-plugin-persistedstate');
  const pinia = createPinia();
  const trackedStores = new Set<ResettableStore>();
  storeRegistry.set(pinia, trackedStores);
  pinia.use(({ store }) => {
    trackedStores.add(store);
  });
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
  const allStores = storeRegistry.get(pinia);
  if (!allStores) {
    return;
  }
  for (const store of allStores) {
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
