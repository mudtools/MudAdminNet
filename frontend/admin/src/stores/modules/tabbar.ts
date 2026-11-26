import { preferences } from '@/core/preferences';
import { openWindow, startProgress, stopProgress } from '@/utils';
import { createTabbarStore } from '@mud/stores';

export { getTabKey } from '@mud/stores';

export const useTabbarStore = createTabbarStore({
  openWindow,
  preferences,
  startProgress,
  stopProgress,
  storage: sessionStorage,
});
