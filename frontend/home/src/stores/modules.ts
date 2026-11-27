import { preferences } from '@/core/preferences';
import { runtime } from '@/runtime';
import { createAccessStore, createTabbarStore } from '@mud/stores';

function openWindow(url: string, options?: { target?: string }) {
  window.open(url, options?.target ?? '_blank', 'noopener,noreferrer');
}

export const useAccessStore = createAccessStore(runtime.session);

export const useTabbarStore = createTabbarStore({
  openWindow,
  preferences,
  startProgress: () => {},
  stopProgress: () => {},
  storage: localStorage,
});
