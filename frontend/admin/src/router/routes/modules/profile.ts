import type { RouteRecordRaw } from 'vue-router';

const routes: RouteRecordRaw[] = [
  {
    meta: {
      order: -1,
      title: 'ui.widgets.profile',
      hideInMenu: true,
      requireHomeRedirect: true,
    },
    name: 'Profile',
    path: '/profile',
    component: () => import('@/views/_core/profile/index.vue'),
  },
];

export default routes;
