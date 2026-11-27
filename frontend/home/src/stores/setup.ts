import { runtime } from '@/runtime';
import { createStoreController } from '@mud/stores';

const controller = createStoreController(() => runtime.session.clear());

export const { initStores, resetAllStores } = controller;
