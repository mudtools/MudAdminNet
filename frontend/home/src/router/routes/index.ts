import type { RouteRecordRaw } from 'vue-router';

import { coreRoutes, fallbackNotFoundRoute } from './core';
import dashboardRoutes from './modules/dashboard';
import messageRoutes from './modules/messages';
import workflowRoutes from './modules/workflow';

const routes: RouteRecordRaw[] = [...coreRoutes, fallbackNotFoundRoute];

const accessRoutes: RouteRecordRaw[] = [
  ...dashboardRoutes,
  ...messageRoutes,
  ...workflowRoutes,
];
const coreRouteNames = [
  'Authentication',
  'Entry',
  'Forbidden',
  'Login',
  'Root',
];

export { accessRoutes, coreRouteNames, routes };
