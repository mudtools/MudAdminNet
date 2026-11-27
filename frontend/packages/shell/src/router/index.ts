export {
  generateAccessible,
  removeGeneratedRoutes,
  setObjToUrlParams,
} from './generate-access';
export { generateMenus } from './generate-menus';
export { generateRoutesByBackend } from './generate-routes-backend';
export {
  generateRoutesByFrontend,
  hasAuthority,
} from './generate-routes-frontend';
export { mergeRouteModules, type RouteModuleType } from './merge-route-modules';
export type {
  ComponentRecordType,
  GenerateMenuAndRoutesOptions,
  RouteMeta,
  RouteRecordStringComponent,
} from './types';
