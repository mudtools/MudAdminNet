import type { RouteRecordRaw } from 'vue-router';

const routes: RouteRecordRaw[] = [
  {
    meta: {
      group: 'overview',
      order: -1,
      title: 'page.dashboard.title',
      icon: 'lucide:layout-dashboard',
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
          // 概览为单页直达：分析页不作为独立菜单项，仅承载 URL /analytics
          affixTab: true,
          hideInMenu: true,
          title: 'page.dashboard.analytics',
        },
      },
    ],
  },
  {
    component: () => import('@/views/_core/about/index.vue'),
    meta: {
      group: 'other',
      icon: 'lucide:copyright',
      order: 9999,
      title: 'demos.vben.about',
    },
    name: 'About',
    path: '/vben-admin/about',
  },
];

export default routes;
