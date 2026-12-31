import type { createAccessStore, createTabbarStore } from '@mud/stores';

import type { Component, ComputedRef, InjectionKey } from 'vue';
import type { RouteLocationNormalized } from 'vue-router';

import { defineComponent, h, inject, provide } from 'vue';

import BasicLayout from './layouts/basic/layout.vue';

type AccessStore = ReturnType<ReturnType<typeof createAccessStore>>;
type TabbarStore = ReturnType<ReturnType<typeof createTabbarStore>>;

interface ShellOpenWindowOptions {
  noopener?: boolean;
  noreferrer?: boolean;
  target?: string;
}

interface TabsController {
  closeAllTabs: () => Promise<void>;
  closeCurrentTab: (tab?: RouteLocationNormalized) => Promise<void>;
  closeLeftTabs: (tab?: RouteLocationNormalized) => Promise<void>;
  closeOtherTabs: (tab?: RouteLocationNormalized) => Promise<void>;
  closeRightTabs: (tab?: RouteLocationNormalized) => Promise<void>;
  closeTabByKey: (key: string) => Promise<void>;
  getTabDisableState: (
    tab?: RouteLocationNormalized,
  ) => Record<string, boolean>;
  openTabInNewWindow: (tab?: RouteLocationNormalized) => Promise<void>;
  refreshTab: (name?: string) => Promise<void>;
  toggleTabPin: (tab?: RouteLocationNormalized) => Promise<void>;
  unpinTab: (tab?: RouteLocationNormalized) => Promise<void>;
}

export interface ShellOptions {
  openWindow: (url: string, options?: ShellOpenWindowOptions) => void;
  useAccessStore: () => AccessStore;
  useContentMaximize: () => {
    contentIsMaximize: ComputedRef<boolean>;
    toggleMaximize: () => void;
  };
  useRefresh: () => { refresh: () => Promise<void> | void };
  useTabbarStore: () => TabbarStore;
  useTabs: () => TabsController;
}

export const shellContextKey: InjectionKey<ShellOptions> = Symbol('mud-shell');

export function useShell(): ShellOptions {
  const options = inject(shellContextKey, null);
  if (!options) {
    // i18n-ignore 组合根装配期内部错误，仅供开发排查
    throw new Error('Shell 依赖未由应用组合根提供');
  }
  return options;
}

function withShell(options: ShellOptions, component: Component) {
  return defineComponent({
    name: 'ShellProvider',
    setup(_, { attrs, slots }) {
      provide(shellContextKey, options);
      return () => h(component, attrs, slots);
    },
  });
}

function createShell(options: ShellOptions) {
  return withShell(options, BasicLayout);
}

export { createShell };
