import type { RouteRecordRaw } from 'vue-router';

import { BIZ_DOMAIN } from '@/config';

const routes: RouteRecordRaw[] = [
  {
    component: () => import('@/views/messages/index.vue'),
    meta: {
      domain: BIZ_DOMAIN,
      icon: 'lucide:inbox',
      title: '消息中心',
    },
    name: 'BizMessages',
    path: '/messages',
  },
];

export default routes;
