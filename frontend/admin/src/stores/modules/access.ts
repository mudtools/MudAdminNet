import { runtime } from '@/runtime';
import { createAccessStore } from '@mud/stores';

export const useAccessStore = createAccessStore(runtime.session);
