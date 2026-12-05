import type { RouteRecordRaw } from 'vue-router';

import { IFrameView } from '@/layouts';

const {
  version,
  // vite inject-metadata 插件注入的全局变量
} = __VBEN_ADMIN_METADATA__ || {};

const routes: RouteRecordRaw[] = [
  {
    meta: {
      order: -1,
      title: 'page.dashboard.title',
    },
    name: 'Dashboard',
    path: '/dashboard',
    redirect: '/analytics',
    children: [
      {
        name: 'Analytics',
        path: '/analytics',
        component: () => import('@/views/dashboard/analytics/index.vue'),
        meta: {
          affixTab: true,
          title: 'page.dashboard.analytics',
        },
      },
      {
        name: 'VbenDocument',
        path: '/vben-admin/document',
        component: IFrameView,
        meta: {
          icon: 'lucide:book-open-text',
          keepAlive: true,
          link: 'https://www.mudtools.cn/',
          title: 'demos.vben.document',
        },
      },
      {
        name: 'ChangeLog',
        path: '/changelog',
        component: () => import('@/views/_core/changelog/index.vue'),
        meta: {
          icon: 'lucide:book-open-text',
          keepAlive: true,
          title: 'page.changelog.title',
          badge: `v${version}`,
          badgeVariants: 'bg-primary',
        },
      },
    ],
  },
  {
    component: () => import('@/views/_core/about/index.vue'),
    meta: {
      icon: 'lucide:copyright',
      order: 9999,
      title: 'demos.vben.about',
    },
    name: 'About',
    path: '/vben-admin/about',
  },
];

export default routes;
