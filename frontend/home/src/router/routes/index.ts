import type { RouteRecordRaw } from 'vue-router';

import { coreRoutes, fallbackNotFoundRoute } from './core';
import dashboardRoutes from './modules/dashboard';
import messageRoutes from './modules/messages';

const routes: RouteRecordRaw[] = [...coreRoutes, fallbackNotFoundRoute];

const accessRoutes: RouteRecordRaw[] = [...dashboardRoutes, ...messageRoutes];
const coreRouteNames = [
  'Authentication',
  'Entry',
  'Forbidden',
  'Login',
  'Root',
];

export { accessRoutes, coreRouteNames, routes };
