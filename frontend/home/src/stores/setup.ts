import { runtime } from '@/runtime';
import { clearSelectorCache } from '@mud/selectors';
import { createStoreController } from '@mud/stores';

const controller = createStoreController(() => {
  runtime.session.clear();
  clearSelectorCache();
});

export const { initStores, resetAllStores } = controller;
