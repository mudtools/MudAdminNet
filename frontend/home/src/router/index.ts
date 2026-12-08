import {
  createRouter,
  createWebHashHistory,
  createWebHistory,
} from 'vue-router';

import { createRouterGuard } from './guard';
import { routes } from './routes';

declare module 'vue-router' {
  interface RouteMeta {
    /** 标题名称：内置菜单为 i18n 键，自定义菜单回退中文展示名，下游统一用 $t 渲染 */
    title?: string;
  }
}

const router = createRouter({
  history:
    import.meta.env.VITE_ROUTER_HISTORY === 'hash'
      ? createWebHashHistory(import.meta.env.VITE_BASE)
      : createWebHistory(import.meta.env.VITE_BASE),
  routes,
  scrollBehavior: (to, _from, savedPosition) => {
    if (savedPosition) {
      return savedPosition;
    }
    return to.hash ? { behavior: 'smooth', el: to.hash } : { left: 0, top: 0 };
  },
});

createRouterGuard(router);

export { router };
