/**
 * 路由菜单契约（后端 GET /system/menu/getRouters 的 RouterVo 投影）。
 *
 * 三端共用同一份定义：admin / home / app 不再各自声明（历史 admin 的 `Menu`
 * 与 home 的 `BizMenu` 曾出现幻影字段与语义漂移）。
 * 注意：
 * 1. 这是「路由视图」而非菜单管理页的数据库实体，字段集合以后端 RouterVo 为准；
 * 2. 后端 JSON 忽略 null 字段，因此这里一律用可选属性表达，不写 `| null`。
 */

import type { ID } from './common.js';

/** 路由 meta（对应后端 RouterMetaVo） */
export interface RouteMenuMeta {
  /** 激活菜单路径（隐藏页高亮用） */
  activeMenu?: string;
  /** 内置菜单的国际化键；为空表示 title 即中文展示名 */
  i18nKey?: string;
  icon?: string;
  /** 内链地址（http(s) 开头） */
  link?: string;
  /** true 表示不参与 keep-alive 缓存 */
  noCache?: boolean;
  /** 侧边栏分组标识（一级菜单分组标题，如 overview/business/ai/platform/other） */
  group?: string;
  title?: string;
}

/** 路由菜单节点（对应后端 RouterVo） */
export interface RouteMenu {
  /** 子路由始终显示（即使只有一个子节点） */
  alwaysShow?: boolean;
  children?: RouteMenu[];
  /** 组件标识：目录为 Layout/ParentView，页面为 views 下的注册表 key */
  component?: string;
  /** 菜单所属域（admin/biz） */
  domain?: string;
  /** 业务应用ID；缺省表示跨应用通用菜单 */
  businessAppId?: ID;
  /** 侧边栏/导航是否隐藏 */
  hidden?: boolean;
  /** 是否为 APP 入口（后端 deviceType=app 时按此剪枝） */
  mobile?: boolean;
  /** 侧边栏分组标识（Layout 包装节点也会带；优先于 meta.group） */
  group?: string;
  meta?: RouteMenuMeta;
  name?: string;
  path: string;
  /** 路由参数（JSON 字符串） */
  query?: string;
  redirect?: string;
  /** 扩展路由 meta（JSON 字符串，前端合并且不被预设字段覆盖） */
  ext?: string;
}
