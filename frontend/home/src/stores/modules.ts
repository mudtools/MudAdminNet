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
  // 与 admin 对齐：标签页只在当前会话内有效，刷新后按当前路由重建
  storage: sessionStorage,
});
