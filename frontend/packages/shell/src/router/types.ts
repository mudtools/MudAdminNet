import type { ID } from '@mud/contracts';

import type { Component } from 'vue';
import type { RouteRecordRaw } from 'vue-router';

export interface RouteMeta {
  /** 激活图标（菜单/tab） */
  activeIcon?: string;
  /** 当前激活的菜单，需要激活父级菜单时使用 */
  activePath?: string;
  /** 是否固定标签页 */
  affixTab?: boolean;
  /** 固定标签页的顺序 */
  affixTabOrder?: number;
  /** 需要特定角色标识才可以访问 */
  authority?: string[];
  /** 徽标 */
  badge?: string;
  /** 徽标类型 */
  badgeType?: 'dot' | 'normal';
  /** 徽标颜色 */
  badgeVariants?:
    'default' | 'destructive' | 'primary' | 'success' | 'warning' | string;
  /** 归属业务应用 */
  businessAppId?: ID | null;
  /** 路由所属正式域 */
  domain?: string;
  /** 是否开放移动端入口 */
  mobile?: boolean;
  /** 路由对应 dom 是否缓存 */
  domCached?: boolean;
  /** 侧边栏分组标识（一级菜单分组标题，如 overview/business/ai/platform/other） */
  group?: string;
  /** 路由完整路径作为 key（默认 true） */
  fullPathKey?: boolean;
  /** 子级在菜单中不展现 */
  hideChildrenInMenu?: boolean;
  /** 面包屑中不展现 */
  hideInBreadcrumb?: boolean;
  /** 菜单中不展现 */
  hideInMenu?: boolean;
  /** 标签页中不展现 */
  hideInTab?: boolean;
  /** 图标（菜单/tab） */
  icon?: Component | string;
  /** iframe 地址 */
  iframeSrc?: string;
  /** 忽略权限，直接可以访问 */
  ignoreAccess?: boolean;
  /** 开启 KeepAlive 缓存 */
  keepAlive?: boolean;
  /** 外链 - 跳转路径 */
  link?: string;
  /** 路由是否已经加载过 */
  loaded?: boolean;
  /** 标签页最大打开数量 */
  maxNumOfOpenTab?: number;
  /** 菜单可见，但访问时重定向到 403 */
  menuVisibleWithForbidden?: boolean;
  /** 不使用基础布局（仅顶级生效） */
  noBasicLayout?: boolean;
  /** 在新窗口打开 */
  openInNewWindow?: boolean;
  /** 路由 -> 菜单排序 */
  order?: number;
  /** 菜单携带的参数 */
  query?: Record<string, any>;
  /** 切换租户时是否需要回首页 */
  requireHomeRedirect?: boolean;
  /** 标题名称 */
  title: string;
}

/** 将 RouteRecordRaw 的 component 属性改为 string，用于后端返回的路由 */
export type RouteRecordStringComponent<T = string> = Omit<
  RouteRecordRaw,
  'children' | 'component'
> & {
  children?: RouteRecordStringComponent<T>[];
  component: T;
};

export type ComponentRecordType = Record<string, () => Promise<Component>>;

export interface GenerateMenuAndRoutesOptions {
  fetchMenuListAsync?: () => Promise<RouteRecordStringComponent[]>;
  forbiddenComponent?: RouteRecordRaw['component'];
  layoutMap?: ComponentRecordType;
  pageMap?: ComponentRecordType;
  roles?: string[];
  router: import('vue-router').Router;
  routes: RouteRecordRaw[];
}
