import type { RouteRecordRaw } from 'vue-router';

import { BIZ_HOME_PATH } from '@/config';
import { BasicLayout } from '@/layouts';

const AuthPageLayout = () => import('@/layouts/auth.vue');

const fallbackNotFoundRoute: RouteRecordRaw = {
  component: () => import('@/views/_core/fallback/not-found.vue'),
  meta: {
    hideInBreadcrumb: true,
    hideInMenu: true,
    hideInTab: true,
    title: '404',
  },
  name: 'FallbackNotFound',
  path: '/:path(.*)*',
};

const coreRoutes: RouteRecordRaw[] = [
  {
    component: BasicLayout,
    meta: {
      hideInBreadcrumb: true,
      title: 'Root',
    },
    name: 'Root',
    path: '/',
    redirect: BIZ_HOME_PATH,
    children: [],
  },
  {
    component: () => import('@/views/_core/fallback/forbidden.vue'),
    meta: {
      hideInBreadcrumb: true,
      hideInMenu: true,
      hideInTab: true,
      title: '403',
    },
    name: 'Forbidden',
    path: '/403',
  },
  /**
   * 加载失败兜底页（网络中断 / 后端重启 / 网关 5xx）。
   * 与管理端同口径：这里**不清会话**，页面上的「刷新」按钮会用原令牌重试。
   */
  {
    component: () => import('@/views/_core/fallback/internal-error.vue'),
    meta: {
      hideInBreadcrumb: true,
      hideInMenu: true,
      hideInTab: true,
      title: '500',
    },
    name: 'InternalError',
    path: '/500',
  },
  {
    component: AuthPageLayout,
    meta: {
      hideInTab: true,
      title: 'pages.home.router.login',
    },
    name: 'Authentication',
    path: '/auth',
    redirect: '/auth/login',
    children: [
      {
        component: () => import('@/views/_core/authentication/login.vue'),
        meta: { title: 'pages.home.router.login' },
        name: 'Login',
        path: 'login',
      },
      {
        component: () => import('@/views/entry/index.vue'),
        meta: { title: 'pages.home.router.entry' },
        name: 'Entry',
        path: 'entry',
      },
    ],
  },
];

export { coreRoutes, fallbackNotFoundRoute };
