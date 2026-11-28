import type { RouteMenu, RouteMenuMeta } from '@mud/contracts';

import { runtime } from '@/runtime';

/**
 * @description: 菜单meta
 * @param title 菜单名
 * @param icon 菜单图标
 * @param noCache 是否不缓存
 * @param link 外链链接
 *
 * 契约来源：@mud/contracts 的 RouteMenuMeta；这里把管理端必定存在的字段收窄为必填。
 */
export interface MenuMeta extends RouteMenuMeta {
  icon: string;
  noCache: boolean;
  title: string;
}

/**
 * @description: 路由菜单（后端 getRouters 的 RouterVo）
 * 契约来源：@mud/contracts 的 RouteMenu；这里把管理端必定存在的字段收窄为必填。
 */
export interface Menu extends RouteMenu {
  children: Menu[];
  component: string;
  hidden: boolean;
  meta: MenuMeta;
  name: string;
  path: string;
}

/**
 * 获取用户所有菜单
 */
export async function getAllMenusApi() {
  return runtime.http.get<Menu[]>('/system/menu/getRouters');
}
