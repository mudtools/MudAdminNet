import { useContentMaximize, useRefresh, useTabs } from '@/hooks';
import { useAccessStore, useTabbarStore } from '@/stores';
import { createShell } from '@mud/shell';

function openWindow(url: string, options?: { target?: string }) {
  window.open(url, options?.target ?? '_blank', 'noopener,noreferrer');
}

export const ShellBasicLayout = createShell({
  openWindow,
  useAccessStore,
  useContentMaximize,
  useRefresh,
  useTabbarStore,
  useTabs,
});
