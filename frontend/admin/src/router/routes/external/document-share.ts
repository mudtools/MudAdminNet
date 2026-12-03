import type { RouteRecordRaw } from 'vue-router';

const routes: RouteRecordRaw[] = [
  {
    component: () => import('@/views/document/public-share/index.vue'),
    meta: {
      hideInBreadcrumb: true,
      hideInMenu: true,
      hideInTab: true,
      ignoreAccess: true,
      title: '文档分享',
    },
    name: 'DocumentPublicShare',
    path: '/s/:code',
  },
];

export default routes;
