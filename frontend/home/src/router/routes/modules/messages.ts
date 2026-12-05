import type { RouteRecordRaw } from 'vue-router';

import { BIZ_DOMAIN } from '@/config';

const routes: RouteRecordRaw[] = [
  {
    component: () => import('@/views/messages/index.vue'),
    meta: {
      domain: BIZ_DOMAIN,
      icon: 'lucide:inbox',
      title: 'pages.home.router.messages',
    },
    name: 'BizMessages',
    path: '/messages',
  },
];

export default routes;
