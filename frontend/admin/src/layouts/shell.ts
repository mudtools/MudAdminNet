import { useContentMaximize, useRefresh, useTabs } from '@/hooks';
import { useAccessStore, useTabbarStore } from '@/stores';
import { openWindow } from '@/utils';
import { createShell } from '@mud/shell';

export const ShellBasicLayout = createShell({
  openWindow,
  useAccessStore,
  useContentMaximize,
  useRefresh,
  useTabbarStore,
  useTabs,
});
