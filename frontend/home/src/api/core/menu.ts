import type { RouteMenu } from '@mud/contracts';

import { runtime } from '@/runtime';

/** 业务端动态路由菜单（与三端共用 @mud/contracts 的 RouteMenu 契约） */
export type BizMenu = RouteMenu;

export function getRouters() {
  return runtime.http.get<BizMenu[]>('/system/menu/getRouters');
}
