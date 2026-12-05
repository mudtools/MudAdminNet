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
