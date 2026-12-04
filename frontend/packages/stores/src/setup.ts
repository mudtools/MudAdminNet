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

/**
 * Pinia 没有「遍历全部 store」的公开 API，只把内部注册表 `_s` 声明成带类型的字段，
 * 避免用 `as any` 读私有字段；运行时行为与直接读 `pinia._s` 完全一致。
 */
interface PiniaStoreRegistry {
  _s: Map<string, { $id?: string; $reset?: () => void }>;
}

function registeredStores(pinia: Pinia) {
  return (pinia as unknown as PiniaStoreRegistry)._s;
}

export function resetPiniaStores(pinia: Pinia | undefined) {
  if (!pinia) {
    return;
  }
  const allStores = registeredStores(pinia);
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
