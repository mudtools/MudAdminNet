import type { ComponentRecordType } from '@mud/shell/router';

import type { Component } from 'vue';
import type { Router, RouteRecordRaw } from 'vue-router';

import { getRouters } from '@/api';
import {
  removeGeneratedRoutes as clearGeneratedRoutes,
  generateAccessible,
} from '@mud/shell/router';

import { bizMenuToRoutes } from './biz-menu-to-routes';

let activeRouter: Router | undefined;

const localPages = import.meta.glob('../views/**/*.vue') as Record<
  string,
  () => Promise<Component>
>;

/** 共享包提供、但不在业务端 views 目录下的页面 */
const sharedPages: Record<string, () => Promise<Component>> = {
  'workflow/start/index': async () =>
    (await import('@mud/workflow/views')).LeaveStartView,
};

const pageMap = {
  ...localPages,
  ...sharedPages,
} as unknown as ComponentRecordType;

const forbiddenComponent = () => import('@/views/_core/fallback/forbidden.vue');
const NotFoundComponent = () => import('@/views/_core/fallback/not-found.vue');

/**
 * 业务端动态菜单/路由生成。
 *
 * 与之前「手工 toRoute/toMenu」的区别：统一复用 `@mud/shell/router` 的生成器，
 * 获得与管理端一致的 redirect 计算、keep-alive 包装与菜单排序；业务差异仅保留在
 * `bizMenuToRoutes` 适配器中（domain 过滤与业务元数据）。
 */
async function generateAccess({
  router,
  routes,
}: {
  router: Router;
  routes: RouteRecordRaw[];
}) {
  activeRouter = router;

  return await generateAccessible({
    fetchMenuListAsync: async () => bizMenuToRoutes(await getRouters()),
    forbiddenComponent,
    layoutMap: {
      BasicLayout: async () => (await import('@/layouts')).BasicLayout,
      NotFoundComponent,
    } as unknown as ComponentRecordType,
    pageMap,
    router,
    routes,
  });
}

/**
 * 清空上一次生成的动态路由。
 * 业务端调用方（登出/切换账号）不持有 router 实例，这里记录最近一次 generateAccess 的 router。
 */
function removeGeneratedRoutes() {
  if (activeRouter) {
    clearGeneratedRoutes(activeRouter);
  }
}

export { generateAccess, removeGeneratedRoutes };
