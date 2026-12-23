import type { RouteRecordRaw } from 'vue-router';

import { BIZ_DOMAIN } from '@/config';
import { BIZ_FORM_START_PATH } from '@/constants/workflow-paths';

const routes: RouteRecordRaw[] = [
  {
    component: () => import('@/views/workflow/form/start.vue'),
    meta: {
      domain: BIZ_DOMAIN,
      hideInMenu: true,
      title: 'pages.home.router.formStart',
    },
    name: 'WorkflowFormStart',
    path: BIZ_FORM_START_PATH,
  },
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
