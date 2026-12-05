import type { RouteRecordRaw } from 'vue-router';

import { BIZ_DOMAIN } from '@/config';

const routes: RouteRecordRaw[] = [
  {
    component: () => import('@/views/workflow/leave/start.vue'),
    meta: {
      domain: BIZ_DOMAIN,
      hideInMenu: true,
      title: 'pages.home.router.leaveStart',
    },
    name: 'WorkflowLeaveStart',
    path: '/workflow/leave/start',
  },
];

export default routes;
