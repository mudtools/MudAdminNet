import type { RouteRecordRaw } from 'vue-router';

import { BIZ_DOMAIN } from '@/config';

const routes: RouteRecordRaw[] = [
  {
    component: () => import('@/views/dashboard/index.vue'),
    meta: {
      domain: BIZ_DOMAIN,
      icon: 'lucide:layout-dashboard',
      // 工作台固定在菜单首位
      order: -1,
      title: '工作台',
    },
    name: 'BizDashboard',
    path: '/dashboard',
  },
  {
    component: () => import('@/views/profile/index.vue'),
    meta: {
      domain: BIZ_DOMAIN,
      hideInMenu: true,
      title: '个人中心',
    },
    name: 'BizProfile',
    path: '/profile',
  },
];

export default routes;
